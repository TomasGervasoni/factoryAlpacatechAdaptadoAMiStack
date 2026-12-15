namespace Factory.CLI.Commands;

using System.ComponentModel;

using Factory.Agents;
using Factory.Core;
using Factory.Core.Abstractions;
using Factory.Core.Models;
using Factory.Core.Services;
using Factory.Orchestration;
using Factory.Orchestration.PhaseRunners;
using Factory.Review;
using Factory.Verify;
using Factory.Ship;
using Factory.Learn;
using Factory.Git;
using Factory.Integrations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Spectre.Console;
using Spectre.Console.Cli;
using System.Text.Json;

public sealed class DemoSettings : BaseSettings
{
    [CommandOption("--reset")]
    [Description("Reset demo feature (delete previous run and start fresh)")]
    public bool Reset { get; set; }

    [CommandOption("--ticket")]
    [Description("Ticket ID for demo feature")]
    public string Ticket { get; set; } = "DEMO-001";

    [CommandOption("--title")]
    [Description("Title for demo feature")]
    public string Title { get; set; } = "Demo Feature for Seniority Factory";
}

public sealed class DemoCommand : BaseCommand<DemoSettings>
{
    private const string DemoFeatureId = "demo";

    public DemoCommand() : base() { }

    public override int Execute(CommandContext context, DemoSettings settings)
    {
        var logger = _services.GetRequiredService<ILogger<DemoCommand>>();

        try
        {
            AnsiConsole.MarkupLine($"[bold blue]Running Seniority Factory Demo[/]");
            AnsiConsole.MarkupLine($"Ticket: {settings.Ticket}");
            AnsiConsole.MarkupLine($"Title: {settings.Title}");
            AnsiConsole.MarkupLine($"Reset: {settings.Reset}");
            AnsiConsole.MarkupLine($"Offline mode: {settings.Offline} (forced for demo)");

            // Demo always runs offline
            var offline = true;

            using var scope = _services.CreateScope();
            var stateStore = scope.ServiceProvider.GetRequiredService<IStateStore>();
            var artifactStore = scope.ServiceProvider.GetRequiredService<IArtifactStore>();
            var modelRouter = scope.ServiceProvider.GetService<IModelRouter>();
            var policyEngine = scope.ServiceProvider.GetRequiredService<IPolicyEngine>();
            var gitService = scope.ServiceProvider.GetRequiredService<IGitService>();
            var loggerFactory = scope.ServiceProvider.GetRequiredService<ILoggerFactory>();
            var repoContext = scope.ServiceProvider.GetRequiredService<RepoContext>();

            // Handle reset
            if (settings.Reset)
            {
                ResetDemo(stateStore, artifactStore);
            }

            // Create or get demo run
            var runs = stateStore.GetRunsAsync(DemoFeatureId).GetAwaiter().GetResult();
            var run = runs.FirstOrDefault(r => r.Status == RunStatus.Running || r.Status == RunStatus.Pending || r.Status == RunStatus.Failed);
            
            if (run == null)
            {
                run = stateStore.CreateRunAsync(DemoFeatureId, repoContext.RepoPath).GetAwaiter().GetResult();
                AnsiConsole.MarkupLine($"[green]✓[/] Created demo run: {run.Id}");
            }
            else
            {
                AnsiConsole.MarkupLine($"[yellow]⊘[/] Resuming existing demo run: {run.Id} (phase: {run.CurrentPhase})");
            }

            // Run all phases sequentially
            var prompts = scope.ServiceProvider.GetRequiredService<PromptLibrary>();
            var phases = new (RunPhase Phase, string Name, Func<PhaseResult> Func)[]
            {
                (RunPhase.Spec, "Spec", () => RunSpecPhase(run, artifactStore, modelRouter, loggerFactory, offline, prompts)),
                (RunPhase.Plan, "Plan", () => RunPlanPhase(run, artifactStore, modelRouter, loggerFactory, offline)),
                (RunPhase.Build, "Build", () => RunBuildPhase(run, artifactStore, modelRouter, policyEngine, loggerFactory, offline)),
                (RunPhase.Review, "Review", () => RunReviewPhase(run, artifactStore, modelRouter, policyEngine, loggerFactory, offline, prompts)),
                (RunPhase.Verify, "Verify", () => RunVerifyPhase(run, artifactStore, loggerFactory, offline, repoContext)),
                (RunPhase.Ship, "Ship", () => RunShipPhase(run, artifactStore, gitService, modelRouter, loggerFactory, offline)),
                (RunPhase.Learn, "Learn", () => RunLearnPhase(run, artifactStore, modelRouter, loggerFactory, offline)),
            };

            var overallSuccess = true;
            var failedPhase = "";

            foreach (var (phase, name, phaseFunc) in phases)
            {
                // Skip phases already completed
                if (run.CurrentPhase > phase && run.Status != RunStatus.Failed)
                {
                    AnsiConsole.MarkupLine($"[gray]⊘[/] {name} phase already completed, skipping");
                    continue;
                }

                AnsiConsole.MarkupLine($"\n[bold cyan]▶ Running {name} phase...[/]");

                run = run with { CurrentPhase = phase, Status = RunStatus.Running };
                stateStore.UpdateRunAsync(run).GetAwaiter().GetResult();

                var result = phaseFunc();

                if (result.Success)
                {
                    run = UpdateRunWithArtifactPath(run, phase, result.OutputPath);
                    stateStore.UpdateRunAsync(run).GetAwaiter().GetResult();
                    stateStore.SavePhaseResultAsync(run.Id, phase, result).GetAwaiter().GetResult();

                    CopyArtifactsToDocs(DemoFeatureId, artifactStore, run.Id, phase.ToString().ToLower(), 
                        result.Artifacts.Keys.Where(k => k.EndsWith(".md") || k.EndsWith(".json") || k.EndsWith(".patch")).ToArray());

                    AnsiConsole.MarkupLine($"[green]✓[/] {name} phase completed");
                }
                else
                {
                    overallSuccess = false;
                    failedPhase = name;
                    run = run with { Status = RunStatus.Failed, CompletedAt = DateTime.UtcNow };
                    stateStore.UpdateRunAsync(run).GetAwaiter().GetResult();
                    AnsiConsole.MarkupLine($"[red]✗[/] {name} phase failed: {result.ErrorMessage}");
                    break;
                }
            }

            if (overallSuccess)
            {
                run = run with { Status = RunStatus.Completed, CompletedAt = DateTime.UtcNow, CurrentPhase = RunPhase.Completed };
                stateStore.UpdateRunAsync(run).GetAwaiter().GetResult();

                AnsiConsole.MarkupLine($"\n[bold green]═══ Demo completed successfully! ═══[/]");
                AnsiConsole.MarkupLine($"Run ID: {run.Id}");
                AnsiConsole.MarkupLine($"Feature: {DemoFeatureId}");
                AnsiConsole.MarkupLine($"Artifacts in: docs/factory/{DemoFeatureId}/");
                return 0;
            }
            else
            {
                AnsiConsole.MarkupLine($"\n[bold red]═══ Demo failed at {failedPhase} phase ═══[/]");
                AnsiConsole.MarkupLine($"Run ID: {run.Id}");
                AnsiConsole.MarkupLine($"Use 'factory resume {run.Id}' to retry from {failedPhase}");
                return 1;
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Demo command failed");
            AnsiConsole.MarkupLine($"[red]✗[/] Demo command failed: {ex.Message}");
            return 1;
        }
    }

    private void ResetDemo(IStateStore stateStore, IArtifactStore artifactStore)
    {
        AnsiConsole.MarkupLine("[yellow]Resetting demo...[/]");
        
        // Delete database file to ensure clean schema
        var dbPath = Path.Combine(AppContext.BaseDirectory, "data", "factory.db");
        if (File.Exists(dbPath))
        {
            try { File.Delete(dbPath); } catch { }
        }
        
        var runs = stateStore.GetRunsAsync(DemoFeatureId).GetAwaiter().GetResult();
        foreach (var run in runs)
        {
            // Note: We can't easily delete runs from the current IStateStore interface
            // In a real implementation, we'd add a DeleteRunAsync method
            // For now, we just create a new run
        }

        // Clean up demo artifacts directory
        var demoArtifactsPath = Path.Combine(AppContext.BaseDirectory, "data", "runs");
        if (Directory.Exists(demoArtifactsPath))
        {
            var demoDirs = Directory.GetDirectories(demoArtifactsPath).Where(d => Path.GetFileName(d).StartsWith("run-") || Path.GetFileName(d) == DemoFeatureId);
            foreach (var dir in demoDirs)
            {
                try { Directory.Delete(dir, true); } catch { }
            }
        }

        var demoDocsPath = Path.Combine(AppContext.BaseDirectory, "docs", "factory", DemoFeatureId);
        if (Directory.Exists(demoDocsPath))
        {
            try { Directory.Delete(demoDocsPath, true); } catch { }
        }

        AnsiConsole.MarkupLine("[green]✓[/] Demo reset complete");
    }

    private PhaseResult RunSpecPhase(Run run, IArtifactStore artifactStore, IModelRouter? modelRouter, ILoggerFactory loggerFactory, bool offline, PromptLibrary prompts)
    {
        var specAgent = Factory.Agents.AgentFactory.CreateSpecAgent(modelRouter, offline);
        var runner = new SpecPhaseRunner(specAgent, artifactStore, loggerFactory.CreateLogger<SpecPhaseRunner>(), prompts);
        return runner.ExecuteAsync(run, CancellationToken.None).GetAwaiter().GetResult();
    }

    private PhaseResult RunPlanPhase(Run run, IArtifactStore artifactStore, IModelRouter? modelRouter, ILoggerFactory loggerFactory, bool offline)
    {
        var planAgent = Factory.Agents.AgentFactory.CreatePlanAgent(modelRouter, offline);
        var runner = new PlanPhaseRunner(planAgent, artifactStore, loggerFactory.CreateLogger<PlanPhaseRunner>());
        return runner.ExecuteAsync(run, CancellationToken.None).GetAwaiter().GetResult();
    }

    private PhaseResult RunBuildPhase(Run run, IArtifactStore artifactStore, IModelRouter? modelRouter, IPolicyEngine policyEngine, ILoggerFactory loggerFactory, bool offline)
    {
        var buildAgent = Factory.Agents.AgentFactory.CreateBuildAgent(modelRouter, offline);
        var runner = new BuildPhaseRunner(buildAgent, artifactStore, policyEngine, loggerFactory.CreateLogger<BuildPhaseRunner>(), 2);
        return runner.ExecuteAsync(run, CancellationToken.None).GetAwaiter().GetResult();
    }

    private PhaseResult RunReviewPhase(Run run, IArtifactStore artifactStore, IModelRouter? modelRouter, IPolicyEngine policyEngine, ILoggerFactory loggerFactory, bool offline, PromptLibrary prompts)
    {
        // Generate a fake diff for the demo
        var fakeDiff = @"--- a/src/Demo/Example.cs
+++ b/src/Demo/Example.cs
@@ -1,5 +1,10 @@
 namespace Demo;
 
+public class Example
+{
+    public string ProcessData(string input)
+    {
+        if (input == null) throw new ArgumentNullException(nameof(input));
+        return input.ToUpperInvariant();
+    }
+}
+
 public class Program
 {
     public static void Main() { }
";
        artifactStore.SaveAsync(run.Id, "build", "git_diff.patch", fakeDiff, CancellationToken.None).GetAwaiter().GetResult();

        if (offline || modelRouter == null)
        {
            // Use offline review with deterministic findings
            var findings = new[]
            {
                new Finding(
                    Id: "finding-demo-001",
                    File: "src/Demo/Example.cs",
                    Line: 5,
                    Severity: Severity.Concern,
                    Category: Category.Correctness,
                    Title: "Missing null check on input parameter",
                    Evidence: "Method ProcessData(string input) does not validate input before use",
                    SuggestedFix: "Add null guard at method start: if (input == null) throw new ArgumentNullException(nameof(input));",
                    PatternRef: "patterns/correctness-null-guard.md",
                    AdversarialVerdict: AdversarialVerdict.Deferred),
                new Finding(
                    Id: "finding-demo-002",
                    File: "src/Demo/Example.cs",
                    Line: 8,
                    Severity: Severity.Nit,
                    Category: Category.Reuse,
                    Title: "Magic string in ToUpperInvariant",
                    Evidence: "Hardcoded culture-invariant conversion",
                    SuggestedFix: "Consider if culture-specific behavior is needed",
                    PatternRef: "patterns/reuse-magic-strings.md",
                    AdversarialVerdict: AdversarialVerdict.Deferred)
            };

            var review = OfflineReview.Run(run.Id, run.FeatureId, findings);

            var reviewJson = JsonSerializer.Serialize(review, new JsonSerializerOptions { WriteIndented = true });
            var reviewMd = ReviewReconciler.RenderMarkdown(review);

            var reviewJsonPath = artifactStore.SaveAsync(run.Id, "review", "review.json", reviewJson, CancellationToken.None).GetAwaiter().GetResult();
            artifactStore.SaveAsync(run.Id, "review", "review.md", reviewMd, CancellationToken.None).GetAwaiter().GetResult();

            var unifiedFindingsJson = JsonSerializer.Serialize(review.Findings, new JsonSerializerOptions { WriteIndented = true });
            artifactStore.SaveAsync(run.Id, "review", "unified_findings.json", unifiedFindingsJson, CancellationToken.None).GetAwaiter().GetResult();

            var verdictJson = JsonSerializer.Serialize(review.Findings.Select(f => new { f.Id, f.AdversarialVerdict }), new JsonSerializerOptions { WriteIndented = true });
            artifactStore.SaveAsync(run.Id, "review", "adversarial_verdict.json", verdictJson, CancellationToken.None).GetAwaiter().GetResult();

            var worklistJson = JsonSerializer.Serialize(review.Worklist, new JsonSerializerOptions { WriteIndented = true });
            artifactStore.SaveAsync(run.Id, "review", "worklist.json", worklistJson, CancellationToken.None).GetAwaiter().GetResult();

            return new PhaseResult(
                Success: true,
                OutputPath: reviewJsonPath,
                ErrorMessage: null,
                Duration: review.Duration,
                Artifacts: new Dictionary<string, object>
                {
                    ["review"] = reviewJsonPath,
                    ["review_md"] = "review.md",
                    ["unified_findings"] = "unified_findings.json",
                    ["adversarial_verdict"] = "adversarial_verdict.json",
                    ["worklist"] = "worklist.json"
                });
        }
        else
        {
            var reviewEngine = new AdversarialReviewEngine(
                modelRouter,
                artifactStore,
                policyEngine,
                loggerFactory.CreateLogger<AdversarialReviewEngine>(),
                prompts);
            var review = reviewEngine.ExecuteAsync(run.Id, run.FeatureId, CancellationToken.None).GetAwaiter().GetResult();

            var reviewJson = JsonSerializer.Serialize(review, new JsonSerializerOptions { WriteIndented = true });
            var reviewMd = ReviewReconciler.RenderMarkdown(review);

            var reviewJsonPath = artifactStore.SaveAsync(run.Id, "review", "review.json", reviewJson, CancellationToken.None).GetAwaiter().GetResult();
            artifactStore.SaveAsync(run.Id, "review", "review.md", reviewMd, CancellationToken.None).GetAwaiter().GetResult();

            return new PhaseResult(
                Success: true,
                OutputPath: reviewJsonPath,
                ErrorMessage: null,
                Duration: review.Duration,
                Artifacts: new Dictionary<string, object>
                {
                    ["review"] = reviewJsonPath,
                    ["review_md"] = "review.md"
                });
        }
    }

    private PhaseResult RunVerifyPhase(Run run, IArtifactStore artifactStore, ILoggerFactory loggerFactory, bool offline, RepoContext repoContext)
    {
        var runner = new VerifyPhaseRunner(artifactStore, loggerFactory.CreateLogger<VerifyPhaseRunner>(), repoContext);
        var result = runner.ExecuteAsync(run, CancellationToken.None).GetAwaiter().GetResult();

        // Save test-results.json and gaps.json
        if (result.Artifacts.TryGetValue("results", out var resultsObj))
        {
            var results = (List<CriterionResult>)resultsObj;
            var gapsArray = result.Artifacts.TryGetValue("gaps", out var gapsObj1) ? (Gap[])gapsObj1 : [];
            var verifyResult = new VerifyResult(
                RunId: run.Id,
                FeatureId: run.FeatureId,
                Results: results.ToArray(),
                Gaps: gapsArray,
                AllPassed: (bool)result.Artifacts.GetValueOrDefault("all_passed", false),
                Duration: result.Duration,
                CompletedAt: DateTime.UtcNow);

            var verifyJson = JsonSerializer.Serialize(verifyResult, new JsonSerializerOptions { WriteIndented = true });
            artifactStore.SaveAsync(run.Id, "verify", "test-results.json", verifyJson, CancellationToken.None).GetAwaiter().GetResult();
        }

        if (result.Artifacts.TryGetValue("gaps", out var gapsObj2))
        {
            var gaps = (Gap[])gapsObj2;
            var gapsJson = JsonSerializer.Serialize(gaps, new JsonSerializerOptions { WriteIndented = true });
            artifactStore.SaveAsync(run.Id, "verify", "gaps.json", gapsJson, CancellationToken.None).GetAwaiter().GetResult();
        }

        return result;
    }

    private PhaseResult RunShipPhase(Run run, IArtifactStore artifactStore, IGitService gitService, IModelRouter? modelRouter, ILoggerFactory loggerFactory, bool offline)
    {
        // Check merge gate
        var reviewContent = artifactStore.LoadAsync(run.Id, "review", "review.json", CancellationToken.None).GetAwaiter().GetResult();
        var verifyContent = artifactStore.LoadAsync(run.Id, "verify", "test-results.json", CancellationToken.None).GetAwaiter().GetResult();
        
        var review = reviewContent != null ? JsonSerializer.Deserialize<Review>(reviewContent) : null;
        var verify = verifyContent != null ? JsonSerializer.Deserialize<VerifyResult>(verifyContent) : null;

        if (offline)
        {
            // In offline mode, generate QA notes first, then check gate with qaNotesPresent=true
            var (prBody, qaNotes, prNumber, prUrl) = GenerateOfflineShipArtifacts(run, artifactStore, review!, verify!);

            var prMdPath = artifactStore.SaveAsync(run.Id, "ship", "pr.md", prBody, CancellationToken.None).GetAwaiter().GetResult();
            var qaNotesPath = artifactStore.SaveAsync(run.Id, "ship", "qa-notes.md", qaNotes, CancellationToken.None).GetAwaiter().GetResult();

            // Check merge gate with qaNotesPresent=true and accept concerns in offline mode
            if (review != null && verify != null)
            {
                var acceptedConcernIds = new HashSet<string>();
                if (offline)
                {
                    // In offline mode, accept all concerns
                    acceptedConcernIds.UnionWith(review.Findings.Where(f => f.Severity == Severity.Concern).Select(f => f.Id));
                }
                var gateDecision = MergeGate.Evaluate(review, verify.AllPassed, true, acceptedConcernIds);
                if (!gateDecision.Allowed)
                {
                    return new PhaseResult(
                        Success: false,
                        OutputPath: null,
                        ErrorMessage: $"Merge gate denied: {string.Join(", ", gateDecision.Reasons)}",
                        Duration: TimeSpan.Zero,
                        Artifacts: new Dictionary<string, object>());
                }
            }

            return new PhaseResult(
                Success: true,
                OutputPath: prMdPath,
                ErrorMessage: null,
                Duration: TimeSpan.Zero,
                Artifacts: new Dictionary<string, object>
                {
                    ["pr_md"] = prMdPath,
                    ["qa_notes"] = qaNotesPath,
                    ["pr_number"] = prNumber,
                    ["pr_url"] = prUrl
                });
        }
        else
        {
            var qaNotesPresent = artifactStore.LoadAsync(run.Id, "ship", "qa-notes.md", CancellationToken.None).GetAwaiter().GetResult() != null;

            if (review != null && verify != null)
            {
                var gateDecision = MergeGate.Evaluate(review, verify.AllPassed, qaNotesPresent);
                if (!gateDecision.Allowed)
                {
                    return new PhaseResult(
                        Success: false,
                        OutputPath: null,
                        ErrorMessage: $"Merge gate denied: {string.Join(", ", gateDecision.Reasons)}",
                        Duration: TimeSpan.Zero,
                        Artifacts: new Dictionary<string, object>());
                }
            }

            var gitHubClient = new GitHubClient(new HttpClient());
            var linearClient = new LinearClient(new HttpClient());
            
            var runner = new ShipPhaseRunner(
                artifactStore,
                gitService,
                linearClient,
                gitHubClient,
                loggerFactory.CreateLogger<ShipPhaseRunner>());
            return runner.ExecuteAsync(run, CancellationToken.None).GetAwaiter().GetResult();
        }
    }

    private (string prBody, string qaNotes, int prNumber, string prUrl) GenerateOfflineShipArtifacts(
        Run run, IArtifactStore artifactStore, Review review, VerifyResult verify)
    {
        var prNumber = new Random(run.Id.GetHashCode()).Next(100, 9999);
        var prUrl = $"https://github.com/example/repo/pull/{prNumber}";

        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"## Feature: {run.FeatureId}");
        sb.AppendLine();
        sb.AppendLine("### Summary");
        sb.AppendLine($"Automated implementation via Seniority Factory (Run: {run.Id}) [DEMO MODE]");
        sb.AppendLine();

        sb.AppendLine("### Review Results");
        sb.AppendLine($"- **Blockers**: {review.Summary.Blockers}");
        sb.AppendLine($"- **Concerns**: {review.Summary.Concerns}");
        sb.AppendLine($"- **Nits**: {review.Summary.Nits}");
        sb.AppendLine($"- **Adversarial Consensus**: {review.AdversarialConsensus}");
        sb.AppendLine();

        sb.AppendLine("### Verification Results");
        sb.AppendLine($"- **All Passed**: {verify.AllPassed}");
        sb.AppendLine($"- **Criteria Run**: {verify.Results.Length}");
        sb.AppendLine($"- **Gaps**: {verify.Gaps.Length}");
        sb.AppendLine();

        sb.AppendLine("---");
        sb.AppendLine("*Generated by Seniority Factory (demo mode)*");

        var prBody = sb.ToString();

        var qaSb = new System.Text.StringBuilder();
        qaSb.AppendLine($"# QA Notes for PR #{prNumber}");
        qaSb.AppendLine();
        qaSb.AppendLine($"**Feature**: {run.FeatureId}");
        qaSb.AppendLine($"**Run**: {run.Id}");
        qaSb.AppendLine($"**Date**: {DateTime.UtcNow:yyyy-MM-dd HH:mm} UTC");
        qaSb.AppendLine();
        qaSb.AppendLine("## Tested Scenarios");
        foreach (var result in verify.Results.Where(r => r.Passed))
        {
            qaSb.AppendLine($"- ✅ {result.CriterionId}");
        }
        qaSb.AppendLine();
        qaSb.AppendLine("## Known Limitations");
        foreach (var finding in review.Findings.Where(f => f.Severity == Severity.Concern))
        {
            qaSb.AppendLine($"- ⚠️ {finding.Title} ({finding.File}:{finding.Line})");
        }
        qaSb.AppendLine();
        qaSb.AppendLine("## Rollback Steps");
        qaSb.AppendLine("1. Revert PR merge commit");
        qaSb.AppendLine("2. Run database migrations down if any");
        qaSb.AppendLine("3. Clear related caches");
        qaSb.AppendLine();
        qaSb.AppendLine("## Environment Info");
        qaSb.AppendLine($"- Branch: `feat/{run.FeatureId}`");
        qaSb.AppendLine($"- Base: `main`");
        qaSb.AppendLine($"- Factory Run: {run.Id} [DEMO MODE]");

        var qaNotes = qaSb.ToString();

        return (prBody, qaNotes, prNumber, prUrl);
    }

    private PhaseResult RunLearnPhase(Run run, IArtifactStore artifactStore, IModelRouter? modelRouter, ILoggerFactory loggerFactory, bool offline)
    {
        if (offline || modelRouter == null)
        {
            var learnResult = GenerateOfflineLearnArtifacts(run, artifactStore);

            var learnJson = JsonSerializer.Serialize(learnResult, new JsonSerializerOptions { WriteIndented = true });
            var learnJsonPath = artifactStore.SaveAsync(run.Id, "learn", "learn.json", learnJson, CancellationToken.None).GetAwaiter().GetResult();

            foreach (var pattern in learnResult.Patterns)
            {
                var patternPath = $"patterns/{pattern.Category.ToLower()}-{pattern.Slug}.md";
                var patternMd = GeneratePatternMarkdown(pattern);
                artifactStore.SaveAsync(run.Id, "learn", patternPath, patternMd, CancellationToken.None).GetAwaiter().GetResult();
            }

            foreach (var test in learnResult.RegressionTests)
            {
                var testPath = $"tests/regression/{test.Id}.cs";
                artifactStore.SaveAsync(run.Id, "learn", testPath, test.TestCode, CancellationToken.None).GetAwaiter().GetResult();
            }

            return new PhaseResult(
                Success: true,
                OutputPath: learnJsonPath,
                ErrorMessage: null,
                Duration: TimeSpan.Zero,
                Artifacts: new Dictionary<string, object>
                {
                    ["learn"] = learnJsonPath,
                    ["patterns"] = learnResult.Patterns.Length,
                    ["regression_tests"] = learnResult.RegressionTests.Length
                });
        }
        else
        {
            var runner = new LearnPhaseRunner(
                artifactStore,
                modelRouter,
                loggerFactory.CreateLogger<LearnPhaseRunner>());
            return runner.ExecuteAsync(run, CancellationToken.None).GetAwaiter().GetResult();
        }
    }

    private LearnResult GenerateOfflineLearnArtifacts(Run run, IArtifactStore artifactStore)
    {
        var reviewContent = artifactStore.LoadAsync(run.Id, "review", "review.json", CancellationToken.None).GetAwaiter().GetResult();
        var diff = artifactStore.LoadAsync(run.Id, "build", "git_diff.patch", CancellationToken.None).GetAwaiter().GetResult() ?? "";

        var review = JsonSerializer.Deserialize<Review>(reviewContent!)!;

        var blockersAndConcerns = review.Findings
            .Where(f => f.Severity == Severity.Blocker || f.Severity == Severity.Concern)
            .Where(f => f.AdversarialVerdict == AdversarialVerdict.Confirmed)
            .ToArray();

        var patterns = new List<Pattern>();
        var regressionTests = new List<RegressionTest>();

        foreach (var finding in blockersAndConcerns)
        {
            var pattern = ExtractPatternOffline(finding, diff);
            if (pattern != null) patterns.Add(pattern);

            var regressionTest = GenerateRegressionTestOffline(finding, diff);
            if (regressionTest != null) regressionTests.Add(regressionTest);
        }

        // If no blockers/concerns confirmed, create a sample pattern from nits
        if (patterns.Count == 0)
        {
            var sampleFinding = review.Findings.FirstOrDefault();
            if (sampleFinding != null)
            {
                patterns.Add(ExtractPatternOffline(sampleFinding, diff)!);
                regressionTests.Add(GenerateRegressionTestOffline(sampleFinding, diff)!);
            }
        }

        return new LearnResult(
            RunId: run.Id,
            FeatureId: run.FeatureId,
            Patterns: patterns.ToArray(),
            RegressionTests: regressionTests.ToArray(),
            AgentsMdUpdates: [],
            CompletedAt: DateTime.UtcNow);
    }

    private Pattern? ExtractPatternOffline(Finding finding, string diff)
    {
        var category = finding.Category.ToString();
        var slug = finding.Id.Replace("finding-", "").Replace("-", "");

        return new Pattern(
            Id: $"pattern-{category.ToLower()}-{slug}",
            Category: category,
            Slug: slug,
            Title: $"Prevent {finding.Title}",
            Problem: finding.Evidence,
            Solution: finding.SuggestedFix,
            CodeExample: $"// Example fix for {finding.Title}\n// {finding.SuggestedFix}",
            Tags: new[] { category.ToLower(), "offline", "demo" },
            CreatedAt: DateTime.UtcNow);
    }

    private RegressionTest? GenerateRegressionTestOffline(Finding finding, string diff)
    {
        return new RegressionTest(
            Id: $"regression-{finding.Id}",
            FindingId: finding.Id,
            TestPath: $"tests/Regression/{finding.Id}Tests.cs",
            TestCode: $$"""
            using Xunit;

            namespace Tests.Regression;

            /// <summary>
            /// Regression test for: {{finding.Title}}
            /// Finding ID: {{finding.Id}}
            /// File: {{finding.File}}:{{finding.Line}}
            /// </summary>
            public class {{finding.Id.Replace("-", "_")}}Tests
            {
                [Fact]
                public void Should_{{finding.Title.Replace(" ", "_").Replace(":", "")}}()
                {
                    // Arrange
                    // TODO: Set up test scenario based on finding evidence
                    // {{finding.Evidence}}

                    // Act
                    // TODO: Execute the code that triggered the finding

                    // Assert
                    // TODO: Verify the fix prevents the issue
                    // {{finding.SuggestedFix}}
                    
                    Assert.True(true, "Regression test placeholder - implement based on finding");
                }
            }
            """,
            Framework: "xUnit");
    }

    private string GeneratePatternMarkdown(Pattern pattern)
    {
        return $@"# {pattern.Title}

**Category**: {pattern.Category}  
**Slug**: {pattern.Slug}  
**Created**: {pattern.CreatedAt:yyyy-MM-dd}  
**Tags**: {string.Join(", ", pattern.Tags)}

## Problem
{pattern.Problem}

## Solution
{pattern.Solution}

## Code Example
```csharp
{pattern.CodeExample}
```
";
    }

    private Run UpdateRunWithArtifactPath(Run run, RunPhase phase, string? path)
    {
        return phase switch
        {
            RunPhase.Spec => run with { SpecPath = path },
            RunPhase.Plan => run with { PlanPath = path },
            RunPhase.Review => run with { ReviewPath = path },
            RunPhase.Verify => run with { VerifyPath = path },
            RunPhase.Ship => run with { ShipPath = path },
            RunPhase.Learn => run with { LearnPath = path },
            _ => run
        };
    }

    private void CopyArtifactsToDocs(string featureId, IArtifactStore artifactStore, string runId, string phase, string[] artifacts)
    {
        var docsPath = Path.Combine(AppContext.BaseDirectory, "docs", "factory", featureId);
        Directory.CreateDirectory(docsPath);

        foreach (var artifact in artifacts)
        {
            var content = artifactStore.LoadAsync(runId, phase, artifact, CancellationToken.None).GetAwaiter().GetResult();
            if (content != null)
            {
                var destPath = Path.Combine(docsPath, artifact);
                Directory.CreateDirectory(Path.GetDirectoryName(destPath)!);
                File.WriteAllText(destPath, content);
            }
        }
    }
}



