namespace Factory.CLI.Commands;

using System.ComponentModel;

using Factory.Core.Abstractions;
using Factory.Core.Models;
using Factory.Core.Services;
using Factory.Orchestration;
using Factory.Ship;
using Factory.Git;
using Factory.Integrations;
using Factory.Review;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Spectre.Console;
using Spectre.Console.Cli;
using System.Text.Json;

public sealed class ShipSettings : BaseSettings
{
    [CommandArgument(0, "<FEATURE_ID>")]
    [Description("Feature ID")]
    public string FeatureId { get; set; } = "";
}

public sealed class ShipCommand : BaseCommand<ShipSettings>
{
    public ShipCommand() : base() { }

    public override int Execute(CommandContext context, ShipSettings settings)
    {
        var logger = _services.GetRequiredService<ILogger<ShipCommand>>();

        try
        {
            AnsiConsole.MarkupLine($"[bold blue]Running Ship phase for {settings.FeatureId}[/]");
            AnsiConsole.MarkupLine($"Offline mode: {settings.Offline}");

            using var scope = _services.CreateScope();
            var stateStore = scope.ServiceProvider.GetRequiredService<IStateStore>();
            var artifactStore = scope.ServiceProvider.GetRequiredService<IArtifactStore>();
            var modelRouter = scope.ServiceProvider.GetService<IModelRouter>();
            var gitService = scope.ServiceProvider.GetRequiredService<IGitService>();
            var loggerFactory = scope.ServiceProvider.GetRequiredService<ILoggerFactory>();

            // Find the latest run for this feature
            var runs = stateStore.GetRunsAsync(settings.FeatureId).GetAwaiter().GetResult();
            var run = runs.FirstOrDefault(r => r.Status == RunStatus.Completed || r.Status == RunStatus.Running);
            
            if (run == null)
            {
                AnsiConsole.MarkupLine($"[red]✗[/] No run found for feature {settings.FeatureId}. Run all previous phases first.");
                return 1;
            }

            // Check if verify phase completed and passed
            var verifyResult = stateStore.GetPhaseResultAsync(run.Id, RunPhase.Verify).GetAwaiter().GetResult();
            if (verifyResult == null || !verifyResult.Success)
            {
                AnsiConsole.MarkupLine($"[red]✗[/] Verify phase not passed for run {run.Id}. Run 'verify' first and ensure all criteria pass.");
                return 1;
            }

            // Check merge gate
            var reviewContent = artifactStore.LoadAsync(run.Id, "review", "review.json", CancellationToken.None).GetAwaiter().GetResult();
            if (reviewContent == null)
            {
                AnsiConsole.MarkupLine($"[red]✗[/] Review not found for run {run.Id}. Run 'review' first.");
                return 1;
            }

            var review = JsonSerializer.Deserialize<Review>(reviewContent)!;
            var verifyContent = artifactStore.LoadAsync(run.Id, "verify", "test-results.json", CancellationToken.None).GetAwaiter().GetResult();
            var verify = verifyContent != null ? JsonSerializer.Deserialize<VerifyResult>(verifyContent) : null;
            var qaNotesPresent = artifactStore.LoadAsync(run.Id, "ship", "qa-notes.md", CancellationToken.None).GetAwaiter().GetResult() != null;

            var gateDecision = MergeGate.Evaluate(review, verify?.AllPassed ?? false, qaNotesPresent);
            if (!gateDecision.Allowed)
            {
                AnsiConsole.MarkupLine($"[red]✗[/] Merge gate denied:");
                foreach (var reason in gateDecision.Reasons)
                {
                    AnsiConsole.MarkupLine($"  - {reason}");
                }
                return 1;
            }

            string prBody, qaNotes;
            int prNumber = 0;
            string prUrl = "";

            if (settings.Offline)
            {
                // Offline mode: generate PR body and QA notes locally
                (prBody, qaNotes, prNumber, prUrl) = GenerateOfflineShipArtifacts(run, artifactStore, review, verify!);
            }
            else
            {
                // Online mode: use ShipPhaseRunner with GitHub/Linear integrations
                var gitHubClient = scope.ServiceProvider.GetService<IGitHubClient>();
                var linearClient = scope.ServiceProvider.GetService<ILinearClient>();

                if (gitHubClient == null)
                {
                    AnsiConsole.MarkupLine($"[red]✗[/] GitHub client not configured. Use --offline or configure GitHub integration.");
                    return 1;
                }

                var shipRunner = new ShipPhaseRunner(
                    artifactStore,
                    gitService,
                    linearClient!,
                    gitHubClient,
                    loggerFactory.CreateLogger<ShipPhaseRunner>());

                var result = shipRunner.ExecuteAsync(run, CancellationToken.None).GetAwaiter().GetResult();

                if (!result.Success)
                {
                    AnsiConsole.MarkupLine($"[red]✗[/] Ship phase failed: {result.ErrorMessage}");
                    return 1;
                }

                prNumber = (int)result.Artifacts.GetValueOrDefault("pr_number", 0);
                prUrl = (string)result.Artifacts.GetValueOrDefault("pr_url", "");
                qaNotes = artifactStore.LoadAsync(run.Id, "ship", "qa-notes.md", CancellationToken.None).GetAwaiter().GetResult() ?? "";
                prBody = ""; // Generated in ShipPhaseRunner
            }

            // Save PR body
            var prMdPath = artifactStore.SaveAsync(run.Id, "ship", "pr.md", prBody, CancellationToken.None).GetAwaiter().GetResult();
            var qaNotesPath = artifactStore.SaveAsync(run.Id, "ship", "qa-notes.md", qaNotes, CancellationToken.None).GetAwaiter().GetResult();

            run = run with { CurrentPhase = RunPhase.Ship, ShipPath = prMdPath };
            stateStore.UpdateRunAsync(run).GetAwaiter().GetResult();

            var phaseResult = new PhaseResult(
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
            stateStore.SavePhaseResultAsync(run.Id, RunPhase.Ship, phaseResult).GetAwaiter().GetResult();

            // Copy to docs
            CopyArtifactsToDocs(settings.FeatureId, artifactStore, run.Id, "ship", 
                new[] { "pr.md", "qa-notes.md" });

            AnsiConsole.MarkupLine($"[green]✓[/] Ship phase completed successfully");
            AnsiConsole.MarkupLine($"  PR: #{prNumber} ({prUrl})");
            AnsiConsole.MarkupLine($"  PR body: {prMdPath}");
            AnsiConsole.MarkupLine($"  QA notes: {qaNotesPath}");

            return 0;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Ship command failed");
            AnsiConsole.MarkupLine($"[red]✗[/] Ship command failed: {ex.Message}");
            return 1;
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
        sb.AppendLine($"Automated implementation via Seniority Factory (Run: {run.Id}) [OFFLINE MODE]");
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
        sb.AppendLine("*Generated by Seniority Factory (offline mode)*");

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
        qaSb.AppendLine(ManualTestGuide.Build(artifactStore.LoadAsync(run.Id, "spec", "criteria.json", CancellationToken.None).GetAwaiter().GetResult()));
        qaSb.AppendLine("## Rollback Steps");
        qaSb.AppendLine("1. Revert PR merge commit");
        qaSb.AppendLine("2. Run database migrations down if any");
        qaSb.AppendLine("3. Clear related caches");
        qaSb.AppendLine();
        qaSb.AppendLine("## Environment Info");
        qaSb.AppendLine($"- Branch: `feat/{run.FeatureId}`");
        qaSb.AppendLine($"- Base: `main`");
        qaSb.AppendLine($"- Factory Run: {run.Id} [OFFLINE MODE]");

        var qaNotes = qaSb.ToString();

        return (prBody, qaNotes, prNumber, prUrl);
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



