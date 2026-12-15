namespace Factory.CLI.Commands;

using System.ComponentModel;

using Factory.Core;
using Factory.Core.Abstractions;
using Factory.Core.Models;
using Factory.Core.Services;
using Factory.Orchestration;
using Factory.Verify;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Spectre.Console;
using Spectre.Console.Cli;
using System.Text.Json;

public sealed class VerifySettings : BaseSettings
{
    [CommandArgument(0, "<FEATURE_ID>")]
    [Description("Feature ID")]
    public string FeatureId { get; set; } = "";

    [CommandOption("--dry-run")]
    [Description("Show what would be verified without executing")]
    public bool DryRun { get; set; }

    [CommandOption("--no-coderabbit")]
    [Description("No correr la revisión de CodeRabbit antes del veredicto de producción")]
    public bool NoCodeRabbit { get; set; }
}

public sealed class VerifyCommand : BaseCommand<VerifySettings>
{
    public VerifyCommand() : base() { }

    public override int Execute(CommandContext context, VerifySettings settings)
    {
        var logger = _services.GetRequiredService<ILogger<VerifyCommand>>();

        try
        {
            AnsiConsole.MarkupLine($"[bold blue]Running Verify phase for {settings.FeatureId}[/]");
            AnsiConsole.MarkupLine($"Dry run: {settings.DryRun}");
            AnsiConsole.MarkupLine($"Offline mode: {settings.Offline}");

            using var scope = _services.CreateScope();
            var stateStore = scope.ServiceProvider.GetRequiredService<IStateStore>();
            var artifactStore = scope.ServiceProvider.GetRequiredService<IArtifactStore>();
            var loggerFactory = scope.ServiceProvider.GetRequiredService<ILoggerFactory>();

            // Find the latest run for this feature
            var runs = stateStore.GetRunsAsync(settings.FeatureId).GetAwaiter().GetResult();
            var run = runs.FirstOrDefault(r => r.Status == RunStatus.Completed || r.Status == RunStatus.Running);
            
            if (run == null)
            {
                AnsiConsole.MarkupLine($"[red]✗[/] No run found for feature {settings.FeatureId}. Run 'spec', 'plan', 'build', and 'review' first.");
                return 1;
            }

            // Check if review phase completed
            var reviewResult = stateStore.GetPhaseResultAsync(run.Id, RunPhase.Review).GetAwaiter().GetResult();
            if (reviewResult == null || !reviewResult.Success)
            {
                AnsiConsole.MarkupLine($"[red]✗[/] Review phase not completed for run {run.Id}. Run 'review' first.");
                return 1;
            }

            if (settings.DryRun)
            {
                AnsiConsole.MarkupLine("[yellow]Dry run - showing criteria that would be verified:[/]");
                var criteriaContent = artifactStore.LoadAsync(run.Id, "spec", "criteria.json", CancellationToken.None).GetAwaiter().GetResult();
                if (criteriaContent != null)
                {
                    AnsiConsole.MarkupLine(criteriaContent);
                }
                return 0;
            }

            // Create and run verify phase
            var repoContext = scope.ServiceProvider.GetRequiredService<RepoContext>();
            var verifyRunner = new VerifyPhaseRunner(artifactStore, loggerFactory.CreateLogger<VerifyPhaseRunner>(), repoContext);
            var result = verifyRunner.ExecuteAsync(run, CancellationToken.None).GetAwaiter().GetResult();

            // Lo que prometen los planes (celular, SEO, favicon, 404, robots/sitemap...): si no se cumple, no sale.
            if (result.Success && WebChecklist.Applies(repoContext.RepoPath))
            {
                var items = WebChecklist.Check(repoContext.RepoPath);
                foreach (var it in items)
                {
                    AnsiConsole.MarkupLine(it.Passed ? $"[green]✓[/] {Markup.Escape(it.Name)}" : $"[red]✗[/] {Markup.Escape(it.Name)}: {Markup.Escape(it.Detail)}");
                }

                artifactStore.SaveAsync(run.Id, "verify", "web-checklist.json", JsonSerializer.Serialize(items, new JsonSerializerOptions { WriteIndented = true }), CancellationToken.None).GetAwaiter().GetResult();
                var failed = items.Where(i => !i.Passed).ToArray();
                if (failed.Length > 0)
                {
                    result = result with { Success = false, ErrorMessage = "Checklist web: falta " + string.Join("; ", failed.Select(f => f.Name)) };
                }
            }

            // Paso previo al veredicto de producción: CodeRabbit revisa, factory corrige critical/major y re-revisa.
            if (result.Success && !settings.Offline && !settings.NoCodeRabbit)
            {
                var modelRouter = scope.ServiceProvider.GetService<IModelRouter>();
                var gate = new CodeRabbitGate(
                    CodeRabbitRunners.Review(repoContext, Environment.GetEnvironmentVariable("CODERABBIT_BASE") ?? "main"),
                    CodeRabbitRunners.Fix(Factory.Agents.AgentFactory.CreateBuildAgent(modelRouter, false), repoContext));
                var outcome = gate.RunAsync(CancellationToken.None).GetAwaiter().GetResult();
                AnsiConsole.MarkupLine(outcome.Passed ? $"[green]✓[/] {Markup.Escape(outcome.Message)}" : $"[red]✗[/] {Markup.Escape(outcome.Message)}");
                foreach (var f in outcome.Remaining)
                {
                    AnsiConsole.MarkupLine($"  [red]{Markup.Escape(f.Severity)}[/] {Markup.Escape(f.File)}: {Markup.Escape(f.Title)}");
                }

                artifactStore.SaveAsync(run.Id, "verify", "coderabbit.json", JsonSerializer.Serialize(outcome, new JsonSerializerOptions { WriteIndented = true }), CancellationToken.None).GetAwaiter().GetResult();
                if (!outcome.Passed)
                {
                    // DO-NOT-SHIP: hallazgos sin resolver o auditoría caída bloquean igual.
                    result = result with { Success = false, ErrorMessage = outcome.Message };
                }
            }

            // Save test-results.json and gaps.json as files
            SaveVerificationArtifacts(run, artifactStore, result);

            if (result.Success)
            {
                run = run with { CurrentPhase = RunPhase.Verify, VerifyPath = result.OutputPath };
                stateStore.UpdateRunAsync(run).GetAwaiter().GetResult();
                stateStore.SavePhaseResultAsync(run.Id, RunPhase.Verify, result).GetAwaiter().GetResult();

                AnsiConsole.MarkupLine($"[green]✓[/] Verify phase completed successfully");
                AnsiConsole.MarkupLine($"  All criteria passed: {result.Artifacts.GetValueOrDefault("all_passed")}");

                if (result.Artifacts.TryGetValue("results", out var resultsObj))
                {
                    var results = (List<CriterionResult>)resultsObj;
                    foreach (var r in results)
                    {
                        var status = r.Passed ? "[green]✓[/]" : "[red]✗[/]";
                        AnsiConsole.MarkupLine($"  {status} {r.CriterionId}: {r.Duration.TotalSeconds:F1}s");
                    }
                }

                if (result.Artifacts.TryGetValue("gaps", out var gapsObj))
                {
                    var gaps = (Gap[])gapsObj;
                    if (gaps.Length > 0)
                    {
                        AnsiConsole.MarkupLine($"[yellow]⚠[/] Gaps found: {gaps.Length}");
                        foreach (var gap in gaps)
                        {
                            AnsiConsole.MarkupLine($"  - {gap.CriterionId}: {gap.Description}");
                        }
                    }
                }

                // Copy to docs
                CopyArtifactsToDocs(settings.FeatureId, artifactStore, run.Id, "verify", 
                    new[] { "test-results.json", "gaps.json" });

                return 0;
            }
            else
            {
                run = run with { Status = RunStatus.Failed, CompletedAt = DateTime.UtcNow };
                stateStore.UpdateRunAsync(run).GetAwaiter().GetResult();
                AnsiConsole.MarkupLine($"[red]✗[/] Verify phase failed: {result.ErrorMessage}");
                return 1;
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Verify command failed");
            AnsiConsole.MarkupLine($"[red]✗[/] Verify command failed: {ex.Message}");
            return 1;
        }
    }

    private void SaveVerificationArtifacts(Run run, IArtifactStore artifactStore, PhaseResult result)
    {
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



