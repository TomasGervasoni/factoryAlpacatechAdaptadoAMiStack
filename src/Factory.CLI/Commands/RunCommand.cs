namespace Factory.CLI.Commands;

using System.ComponentModel;

using Factory.Core.Abstractions;
using Factory.Core.Models;
using Factory.Core.Services;
using Factory.Orchestration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Spectre.Console;
using Spectre.Console.Cli;

public sealed class RunSettings : BaseSettings
{
    [CommandArgument(0, "<FEATURE_ID>")]
    [Description("Feature ID")]
    public string FeatureId { get; set; } = "";

    [CommandOption("--start-phase")]
    [Description("Phase to start from (Spec, Plan, Build, Review, Verify, Ship, Learn)")]
    public string? StartPhase { get; set; }

    [CommandOption("--end-phase")]
    [Description("Phase to end at (Spec, Plan, Build, Review, Verify, Ship, Learn)")]
    public string? EndPhase { get; set; }
}

public sealed class RunCommand : BaseCommand<RunSettings>
{
    public RunCommand() : base() { }

    public override int Execute(CommandContext context, RunSettings settings)
    {
        var logger = _services.GetRequiredService<ILogger<RunCommand>>();

        try
        {
            var startPhase = ParsePhase(settings.StartPhase) ?? RunPhase.Spec;
            var endPhase = ParsePhase(settings.EndPhase);

            AnsiConsole.MarkupLine($"[bold blue]Running pipeline for {settings.FeatureId}[/]");
            AnsiConsole.MarkupLine($"Start phase: {startPhase}");
            AnsiConsole.MarkupLine($"End phase: {endPhase?.ToString() ?? "Learn (all)"}");
            AnsiConsole.MarkupLine($"Offline mode: {settings.Offline}");

            using var scope = _services.CreateScope();
            var pipelineEngine = scope.ServiceProvider.GetRequiredService<PipelineEngine>();

            var run = pipelineEngine.ExecuteAsync(settings.FeatureId, startPhase, endPhase, CancellationToken.None).GetAwaiter().GetResult();

            if (run.Status == RunStatus.Completed)
            {
                AnsiConsole.MarkupLine($"[green]✓[/] Pipeline completed successfully for {settings.FeatureId}");
                AnsiConsole.MarkupLine($"Run ID: {run.Id}");
                return 0;
            }
            else
            {
                AnsiConsole.MarkupLine($"[red]✗[/] Pipeline failed at phase {run.CurrentPhase}: {run.Metadata.GetValueOrDefault("error", "Unknown error")}");
                return 1;
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Run command failed");
            AnsiConsole.MarkupLine($"[red]✗[/] Run command failed: {ex.Message}");
            return 1;
        }
    }

    private RunPhase? ParsePhase(string? phaseStr)
    {
        if (string.IsNullOrEmpty(phaseStr)) return null;
        return Enum.TryParse<RunPhase>(phaseStr, true, out var phase) ? phase : null;
    }
}



