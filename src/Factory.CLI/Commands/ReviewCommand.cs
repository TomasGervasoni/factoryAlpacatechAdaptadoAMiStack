namespace Factory.CLI.Commands;

using System.ComponentModel;

using Factory.Core.Abstractions;
using Factory.Core.Models;
using Factory.Core.Services;
using Factory.Orchestration;
using Factory.Review;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Spectre.Console;
using Spectre.Console.Cli;
using System.Text.Json;

public sealed class ReviewSettings : BaseSettings
{
    [CommandArgument(0, "<FEATURE_ID>")]
    [Description("Feature ID")]
    public string FeatureId { get; set; } = "";

    [CommandOption("--diff")]
    [Description("Path to diff file for review")]
    public string? DiffPath { get; set; }

    [CommandOption("--input")]
    [Description("Path to review-input.json with precomputed findings")]
    public string? InputPath { get; set; }
}

public sealed class ReviewCommand : BaseCommand<ReviewSettings>
{
    public ReviewCommand() : base() { }

    public override int Execute(CommandContext context, ReviewSettings settings)
    {
        var logger = _services.GetRequiredService<ILogger<ReviewCommand>>();

        try
        {
            AnsiConsole.MarkupLine($"[bold blue]Running Review phase for {settings.FeatureId}[/]");
            AnsiConsole.MarkupLine($"Offline mode: {settings.Offline}");

            using var scope = _services.CreateScope();
            var stateStore = scope.ServiceProvider.GetRequiredService<IStateStore>();
            var artifactStore = scope.ServiceProvider.GetRequiredService<IArtifactStore>();
            var modelRouter = scope.ServiceProvider.GetService<IModelRouter>();
            var policyEngine = scope.ServiceProvider.GetRequiredService<IPolicyEngine>();
            var loggerFactory = scope.ServiceProvider.GetRequiredService<ILoggerFactory>();

            // Find the latest run for this feature
            var runs = stateStore.GetRunsAsync(settings.FeatureId).GetAwaiter().GetResult();
            var run = runs.FirstOrDefault(r => r.Status == RunStatus.Completed || r.Status == RunStatus.Running);
            
            if (run == null)
            {
                AnsiConsole.MarkupLine($"[red]✗[/] No run found for feature {settings.FeatureId}. Run 'spec', 'plan', and 'build' first.");
                return 1;
            }

            // Check if build phase completed (we need a diff)
            var buildResult = stateStore.GetPhaseResultAsync(run.Id, RunPhase.Build).GetAwaiter().GetResult();
            if (buildResult == null || !buildResult.Success)
            {
                AnsiConsole.MarkupLine($"[yellow]⚠[/] Build phase not completed. Using empty diff for offline review.");
            }

            Review review;

            if (settings.Offline || modelRouter == null)
            {
                // Offline review using deterministic fixtures
                review = RunOfflineReview(run, artifactStore, settings);
            }
            else
            {
                // Online review with model calls
                var prompts = scope.ServiceProvider.GetRequiredService<PromptLibrary>();
                var reviewEngine = new AdversarialReviewEngine(
                    modelRouter,
                    artifactStore,
                    policyEngine,
                    loggerFactory.CreateLogger<AdversarialReviewEngine>(),
                    prompts);
                review = reviewEngine.ExecuteAsync(run.Id, run.FeatureId, CancellationToken.None).GetAwaiter().GetResult();
            }

            // Save review artifacts
            var reviewJson = JsonSerializer.Serialize(review, new JsonSerializerOptions { WriteIndented = true });
            var reviewMd = ReviewReconciler.RenderMarkdown(review);

            var reviewJsonPath = artifactStore.SaveAsync(run.Id, "review", "review.json", reviewJson, CancellationToken.None).GetAwaiter().GetResult();
            var reviewMdPath = artifactStore.SaveAsync(run.Id, "review", "review.md", reviewMd, CancellationToken.None).GetAwaiter().GetResult();

            // Also save unified findings, adversarial verdict, worklist
            var unifiedFindingsJson = JsonSerializer.Serialize(review.Findings, new JsonSerializerOptions { WriteIndented = true });
            artifactStore.SaveAsync(run.Id, "review", "unified_findings.json", unifiedFindingsJson, CancellationToken.None).GetAwaiter().GetResult();

            var verdictJson = JsonSerializer.Serialize(review.Findings.Select(f => new { f.Id, f.AdversarialVerdict }), new JsonSerializerOptions { WriteIndented = true });
            artifactStore.SaveAsync(run.Id, "review", "adversarial_verdict.json", verdictJson, CancellationToken.None).GetAwaiter().GetResult();

            var worklistJson = JsonSerializer.Serialize(review.Worklist, new JsonSerializerOptions { WriteIndented = true });
            artifactStore.SaveAsync(run.Id, "review", "worklist.json", worklistJson, CancellationToken.None).GetAwaiter().GetResult();

            // Update run
            run = run with { CurrentPhase = RunPhase.Review, ReviewPath = reviewJsonPath };
            stateStore.UpdateRunAsync(run).GetAwaiter().GetResult();

            var phaseResult = new PhaseResult(
                Success: true,
                OutputPath: reviewJsonPath,
                ErrorMessage: null,
                Duration: review.Duration,
                Artifacts: new Dictionary<string, object>
                {
                    ["review"] = reviewJsonPath,
                    ["review_md"] = reviewMdPath,
                    ["unified_findings"] = "unified_findings.json",
                    ["adversarial_verdict"] = "adversarial_verdict.json",
                    ["worklist"] = "worklist.json"
                });
            stateStore.SavePhaseResultAsync(run.Id, RunPhase.Review, phaseResult).GetAwaiter().GetResult();

            // Copy to docs
            CopyArtifactsToDocs(settings.FeatureId, artifactStore, run.Id, "review", 
                new[] { "review.json", "review.md", "unified_findings.json", "adversarial_verdict.json", "worklist.json" });

            AnsiConsole.MarkupLine($"[green]✓[/] Review phase completed successfully");
            AnsiConsole.MarkupLine($"  Findings: {review.Findings.Length}");
            AnsiConsole.MarkupLine($"  Blockers: {review.Summary.Blockers}");
            AnsiConsole.MarkupLine($"  Concerns: {review.Summary.Concerns}");
            AnsiConsole.MarkupLine($"  Nits: {review.Summary.Nits}");
            AnsiConsole.MarkupLine($"  Adversarial consensus: {review.AdversarialConsensus}");
            AnsiConsole.MarkupLine($"  Worklist items: {review.Worklist.Length}");

            return 0;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Review command failed");
            AnsiConsole.MarkupLine($"[red]✗[/] Review command failed: {ex.Message}");
            return 1;
        }
    }

    private Review RunOfflineReview(Run run, IArtifactStore artifactStore, ReviewSettings settings)
    {
        Finding[] findings;

        if (!string.IsNullOrEmpty(settings.InputPath) && File.Exists(settings.InputPath))
        {
            var inputJson = File.ReadAllText(settings.InputPath);
            findings = JsonSerializer.Deserialize<Finding[]>(inputJson) ?? [];
        }
        else if (!string.IsNullOrEmpty(settings.DiffPath) && File.Exists(settings.DiffPath))
        {
            // Generate findings from diff using simple heuristics
            findings = GenerateFindingsFromDiff(settings.DiffPath);
        }
        else
        {
            // Use deterministic fixture findings
            findings = GetDefaultFindings(run.FeatureId);
        }

        return OfflineReview.Run(run.Id, run.FeatureId, findings);
    }

    private Finding[] GenerateFindingsFromDiff(string diffPath)
    {
        var diff = File.ReadAllText(diffPath);
        var findings = new List<Finding>();

        // Simple heuristic: look for common patterns in diff
        var lines = diff.Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            if (line.StartsWith("+") && line.Contains("TODO", StringComparison.OrdinalIgnoreCase))
            {
                findings.Add(new Finding(
                    Id: $"finding-todo-{i}",
                    File: "unknown",
                    Line: i,
                    Severity: Severity.Nit,
                    Category: Category.Correctness,
                    Title: "TODO comment in code",
                    Evidence: line.Trim(),
                    SuggestedFix: "Implement the TODO or remove the comment",
                    PatternRef: null,
                    AdversarialVerdict: AdversarialVerdict.Deferred));
            }
            if (line.StartsWith("+") && (line.Contains("password", StringComparison.OrdinalIgnoreCase) || 
                line.Contains("secret", StringComparison.OrdinalIgnoreCase) ||
                line.Contains("apiKey", StringComparison.OrdinalIgnoreCase)))
            {
                findings.Add(new Finding(
                    Id: $"finding-secret-{i}",
                    File: "unknown",
                    Line: i,
                    Severity: Severity.Blocker,
                    Category: Category.Security,
                    Title: "Potential secret in code",
                    Evidence: line.Trim(),
                    SuggestedFix: "Move secret to environment variable or secure vault",
                    PatternRef: null,
                    AdversarialVerdict: AdversarialVerdict.Deferred));
            }
        }

        return findings.ToArray();
    }

    private Finding[] GetDefaultFindings(string featureId)
    {
        return new[]
        {
            new Finding(
                Id: $"finding-{featureId}-001",
                File: "src/Feature/Example.cs",
                Line: 42,
                Severity: Severity.Concern,
                Category: Category.Correctness,
                Title: "Missing null check on input parameter",
                Evidence: "Method ProcessData(string input) does not validate input before use",
                SuggestedFix: "Add null guard at method start: if (input == null) throw new ArgumentNullException(nameof(input));",
                PatternRef: "patterns/correctness-null-guard.md",
                AdversarialVerdict: AdversarialVerdict.Deferred),
            new Finding(
                Id: $"finding-{featureId}-002",
                File: "src/Feature/Example.cs",
                Line: 55,
                Severity: Severity.Nit,
                Category: Category.Reuse,
                Title: "Duplicated string literal",
                Evidence: "String \"ERROR\" appears 3 times in the file",
                SuggestedFix: "Extract to a constant",
                PatternRef: "patterns/reuse-magic-strings.md",
                AdversarialVerdict: AdversarialVerdict.Deferred)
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
                File.WriteAllText(destPath, content);
            }
        }
    }
}



