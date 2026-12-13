namespace Factory.CLI.Commands;

using System.ComponentModel;
using System.IO;

using Factory.Core;
using Factory.Core.Abstractions;
using Factory.Core.Models;
using Factory.Core.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Spectre.Console;
using Spectre.Console.Cli;

public sealed class StatusSettings : BaseSettings
{
    [CommandArgument(0, "[FEATURE_ID]")]
    [Description("Feature ID (optional - shows all if omitted)")]
    public string? FeatureId { get; set; }
}

public sealed class StatusCommand : BaseCommand<StatusSettings>
{
    public StatusCommand() : base() { }

    public override int Execute(CommandContext context, StatusSettings settings)
    {
        var logger = _services.GetRequiredService<ILogger<StatusCommand>>();

        try
        {
            using var scope = _services.CreateScope();
            var stateStore = scope.ServiceProvider.GetRequiredService<IStateStore>();
            var repoContext = scope.ServiceProvider.GetRequiredService<RepoContext>();

            var runs = stateStore.GetRunsAsync(settings.FeatureId).GetAwaiter().GetResult();

            if (runs.Count == 0)
            {
                AnsiConsole.MarkupLine("[yellow]No runs found[/]");
                if (!string.IsNullOrEmpty(settings.FeatureId))
                {
                    AnsiConsole.MarkupLine($"for feature: {settings.FeatureId}");
                }
                return 0;
            }

            var table = new Table();
            table.AddColumn("Run ID");
            table.AddColumn("Feature ID");
            table.AddColumn("Phase");
            table.AddColumn("Status");
            table.AddColumn("Started");
            table.AddColumn("Completed");
            table.AddColumn("Repo Path");

            foreach (var run in runs)
            {
                var phaseColor = run.Status == RunStatus.Failed ? "red" : 
                                 run.Status == RunStatus.Completed ? "green" : "yellow";
                var statusColor = run.Status == RunStatus.Failed ? "red" : 
                                  run.Status == RunStatus.Completed ? "green" : 
                                  run.Status == RunStatus.Running ? "blue" : "gray";

                table.AddRow(
                    run.Id,
                    run.FeatureId,
                    $"[{phaseColor}]{run.CurrentPhase}[/]",
                    $"[{statusColor}]{run.Status}[/]",
                    run.StartedAt.ToString("yyyy-MM-dd HH:mm:ss"),
                    run.CompletedAt?.ToString("yyyy-MM-dd HH:mm:ss") ?? "-",
                    run.RepoPath ?? "-");
            }

            AnsiConsole.Write(table);

            // Show latest run details if feature specified
            if (!string.IsNullOrEmpty(settings.FeatureId) && runs.Count > 0)
            {
                var latestRun = runs[0];
                AnsiConsole.MarkupLine($"\n[bold]Latest run details for {settings.FeatureId}:[/]");
                AnsiConsole.MarkupLine($"  Run ID: {latestRun.Id}");
                AnsiConsole.MarkupLine($"  Current phase: {latestRun.CurrentPhase}");
                AnsiConsole.MarkupLine($"  Status: {latestRun.Status}");
                AnsiConsole.MarkupLine($"  Repo Path: {latestRun.RepoPath ?? "(not set)"}");
                
                if (latestRun.Status == RunStatus.Failed)
                {
                    AnsiConsole.MarkupLine($"[red]Run failed. Use 'factory resume {latestRun.Id}' to retry from {latestRun.CurrentPhase}[/]");
                }
                else if (latestRun.Status == RunStatus.Running)
                {
                    AnsiConsole.MarkupLine($"[yellow]Run in progress. Current phase: {latestRun.CurrentPhase}[/]");
                }
                else if (latestRun.Status == RunStatus.Completed && latestRun.CurrentPhase != RunPhase.Completed)
                {
                    var nextPhase = GetNextPhase(latestRun.CurrentPhase);
                    AnsiConsole.MarkupLine($"[green]Phase {latestRun.CurrentPhase} completed. Next: {nextPhase}[/]");
                    AnsiConsole.MarkupLine($"Run 'factory {nextPhase.ToString().ToLower()} {settings.FeatureId}' to continue");
                }
            }

            return 0;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Status command failed");
            AnsiConsole.MarkupLine($"[red]✗[/] Status command failed: {ex.Message}");
            return 1;
        }
    }

    private RunPhase GetNextPhase(RunPhase current)
    {
        return current switch
        {
            RunPhase.Spec => RunPhase.Plan,
            RunPhase.Plan => RunPhase.Build,
            RunPhase.Build => RunPhase.Review,
            RunPhase.Review => RunPhase.Verify,
            RunPhase.Verify => RunPhase.Ship,
            RunPhase.Ship => RunPhase.Learn,
            _ => RunPhase.Completed
        };
    }
}



