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

public sealed class BuildSettings : BaseSettings
{
    [CommandArgument(0, "<FEATURE_ID>")]
    [Description("Feature ID")]
    public string FeatureId { get; set; } = "";

    [CommandOption("--execute")]
    [Description("Actually apply changes to working tree (default: dry-run)")]
    public bool Execute { get; set; }

    [CommandOption("--max-parallel")]
    [Description("Maximum parallel tasks")]
    public int MaxParallel { get; set; } = 4;
}

public sealed class BuildCommand : BaseCommand<BuildSettings>
{
    public BuildCommand() : base() { }

    public override int Execute(CommandContext context, BuildSettings settings)
    {
        var logger = _services.GetRequiredService<ILogger<BuildCommand>>();

        try
        {
            AnsiConsole.MarkupLine($"[bold blue]Running Build phase for {settings.FeatureId}[/]");
            AnsiConsole.MarkupLine($"Execute: {settings.Execute}");
            AnsiConsole.MarkupLine($"Max parallel: {settings.MaxParallel}");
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
                AnsiConsole.MarkupLine($"[red]✗[/] No run found for feature {settings.FeatureId}. Run 'spec' and 'plan' first.");
                return 1;
            }

            // Check if plan phase completed
            var planResult = stateStore.GetPhaseResultAsync(run.Id, RunPhase.Plan).GetAwaiter().GetResult();
            if (planResult == null || !planResult.Success)
            {
                AnsiConsole.MarkupLine($"[red]✗[/] Plan phase not completed for run {run.Id}. Run 'plan' first.");
                return 1;
            }

            // Create build agent
            var buildAgent = Factory.Agents.AgentFactory.CreateBuildAgent(modelRouter, settings.Offline);

            // Create and run build phase
            var buildRunner = new BuildPhaseRunner(buildAgent, artifactStore, policyEngine, loggerFactory.CreateLogger<BuildPhaseRunner>(), settings.MaxParallel);
            var result = buildRunner.ExecuteAsync(run, CancellationToken.None).GetAwaiter().GetResult();

            if (result.Success)
            {
                run = run with { CurrentPhase = RunPhase.Build };
                stateStore.UpdateRunAsync(run).GetAwaiter().GetResult();
                stateStore.SavePhaseResultAsync(run.Id, RunPhase.Build, result).GetAwaiter().GetResult();

                AnsiConsole.MarkupLine($"[green]✓[/] Build phase completed successfully");
                AnsiConsole.MarkupLine($"  Commit message: {Markup.Escape(result.OutputPath ?? "")}");
                if (result.Artifacts.TryGetValue("task_results", out var taskResults))
                {
                    AnsiConsole.MarkupLine($"  Task results: {Markup.Escape(taskResults?.ToString() ?? "")}");
                }

                return 0;
            }
            else
            {
                run = run with { Status = RunStatus.Failed, CompletedAt = DateTime.UtcNow };
                stateStore.UpdateRunAsync(run).GetAwaiter().GetResult();
                AnsiConsole.MarkupLine($"[red]✗[/] Build phase failed: {Markup.Escape(result.ErrorMessage ?? "")}");
                return 1;
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Build command failed");
            AnsiConsole.MarkupLine($"[red]✗[/] Build command failed: {Markup.Escape(ex.Message)}");
            return 1;
        }
    }
}



