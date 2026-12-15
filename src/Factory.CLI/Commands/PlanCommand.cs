namespace Factory.CLI.Commands;

using System.ComponentModel;

using Factory.Agents;
using Factory.Core.Abstractions;
using Factory.Core.Models;
using Factory.Core.Services;
using Factory.Orchestration;
using Factory.Orchestration.PhaseRunners;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Spectre.Console;
using Spectre.Console.Cli;

public sealed class PlanSettings : BaseSettings
{
    [CommandArgument(0, "<FEATURE_ID>")]
    [Description("Feature ID")]
    public string FeatureId { get; set; } = "";
}

public sealed class PlanCommand : BaseCommand<PlanSettings>
{
    public PlanCommand() : base() { }

    public override int Execute(CommandContext context, PlanSettings settings)
    {
        var logger = _services.GetRequiredService<ILogger<PlanCommand>>();

        try
        {
            AnsiConsole.MarkupLine($"[bold blue]Running Plan phase for {settings.FeatureId}[/]");
            AnsiConsole.MarkupLine($"Offline mode: {settings.Offline}");

            using var scope = _services.CreateScope();
            var stateStore = scope.ServiceProvider.GetRequiredService<IStateStore>();
            var artifactStore = scope.ServiceProvider.GetRequiredService<IArtifactStore>();
            var modelRouter = scope.ServiceProvider.GetService<IModelRouter>();
            var loggerFactory = scope.ServiceProvider.GetRequiredService<ILoggerFactory>();

            // Find the latest run for this feature
            var runs = stateStore.GetRunsAsync(settings.FeatureId).GetAwaiter().GetResult();
            var run = runs.FirstOrDefault(r => r.Status == RunStatus.Completed || r.Status == RunStatus.Running);
            
            if (run == null)
            {
                AnsiConsole.MarkupLine($"[red]✗[/] No run found for feature {settings.FeatureId}. Run 'spec' first.");
                return 1;
            }

            // Check if spec phase completed
            var specResult = stateStore.GetPhaseResultAsync(run.Id, RunPhase.Spec).GetAwaiter().GetResult();
            if (specResult == null || !specResult.Success)
            {
                AnsiConsole.MarkupLine($"[red]✗[/] Spec phase not completed for run {run.Id}. Run 'spec' first.");
                return 1;
            }

            // Create plan agent
            var planAgent = Factory.Agents.AgentFactory.CreatePlanAgent(modelRouter, settings.Offline);

            // Create and run plan phase
            var planRunner = new PlanPhaseRunner(planAgent, artifactStore, loggerFactory.CreateLogger<PlanPhaseRunner>());
            var result = planRunner.ExecuteAsync(run, CancellationToken.None).GetAwaiter().GetResult();

            if (result.Success)
            {
                run = run with { CurrentPhase = RunPhase.Plan, PlanPath = result.OutputPath };
                stateStore.UpdateRunAsync(run).GetAwaiter().GetResult();
                stateStore.SavePhaseResultAsync(run.Id, RunPhase.Plan, result).GetAwaiter().GetResult();

                AnsiConsole.MarkupLine($"[green]✓[/] Plan phase completed successfully");
                AnsiConsole.MarkupLine($"  plan.md: {result.Artifacts.GetValueOrDefault("plan")}");
                AnsiConsole.MarkupLine($"  tasks.json: {result.Artifacts.GetValueOrDefault("tasks")}");
                AnsiConsole.MarkupLine($"  traceability.json: {result.Artifacts.GetValueOrDefault("traceability")}");

                // Copy artifacts to docs
                CopyArtifactsToDocs(settings.FeatureId, artifactStore, run.Id, "plan", new[] { "plan.md", "tasks.json", "traceability.json" });

                return 0;
            }
            else
            {
                run = run with { Status = RunStatus.Failed, CompletedAt = DateTime.UtcNow };
                stateStore.UpdateRunAsync(run).GetAwaiter().GetResult();
                AnsiConsole.MarkupLine($"[red]✗[/] Plan phase failed: {result.ErrorMessage}");
                return 1;
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Plan command failed");
            AnsiConsole.MarkupLine($"[red]✗[/] Plan command failed: {ex.Message}");
            return 1;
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



