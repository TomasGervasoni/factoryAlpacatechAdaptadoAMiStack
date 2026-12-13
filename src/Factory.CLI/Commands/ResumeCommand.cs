namespace Factory.CLI.Commands;

using System.ComponentModel;
using System.IO;

using Factory.Core;
using Factory.Core.Abstractions;
using Factory.Core.Models;
using Factory.Core.Services;
using Factory.Orchestration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Spectre.Console;
using Spectre.Console.Cli;

public sealed class ResumeSettings : BaseSettings
{
    [CommandArgument(0, "<RUN_ID>")]
    [Description("Run ID to resume")]
    public string RunId { get; set; } = "";
}

public sealed class ResumeCommand : BaseCommand<ResumeSettings>
{
    public ResumeCommand() : base() { }

    public override int Execute(CommandContext context, ResumeSettings settings)
    {
        var logger = _services.GetRequiredService<ILogger<ResumeCommand>>();

        try
        {
            AnsiConsole.MarkupLine($"[bold blue]Resuming run {settings.RunId}[/]");
            AnsiConsole.MarkupLine($"Offline mode: {settings.Offline}");

            using var scope = _services.CreateScope();
            var stateStore = scope.ServiceProvider.GetRequiredService<IStateStore>();
            var pipelineEngine = scope.ServiceProvider.GetRequiredService<PipelineEngine>();
            var repoContext = scope.ServiceProvider.GetRequiredService<RepoContext>();

            var run = stateStore.GetRunAsync(settings.RunId).GetAwaiter().GetResult();
            if (run == null)
            {
                AnsiConsole.MarkupLine($"[red]✗[/] Run {settings.RunId} not found");
                return 1;
            }

            // Check if run belongs to a different repo
            if (run.RepoPath != null)
            {
                var runRepoPath = Path.GetFullPath(run.RepoPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).ToLowerInvariant();
                var currentRepoPath = Path.GetFullPath(repoContext.RepoPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).ToLowerInvariant();
                
                if (!string.Equals(runRepoPath, currentRepoPath, StringComparison.OrdinalIgnoreCase))
                {
                    AnsiConsole.MarkupLine($"[red]✗[/] Este run es de la carpeta {run.RepoPath}. Usá: factory --repo \"{run.RepoPath}\" resume {settings.RunId}");
                    return 1;
                }
            }

            if (run.Status == RunStatus.Completed)
            {
                AnsiConsole.MarkupLine($"[yellow]⊘[/] Run {settings.RunId} is already completed");
                return 0;
            }

            if (run.Status == RunStatus.Cancelled)
            {
                AnsiConsole.MarkupLine($"[red]✗[/] Run {settings.RunId} is cancelled. Cannot resume. Start a new run instead.");
                return 1;
            }

            AnsiConsole.MarkupLine($"Resuming from phase: {run.CurrentPhase}");
            AnsiConsole.MarkupLine($"Previous status: {run.Status}");

            var resumedRun = pipelineEngine.ResumeAsync(settings.RunId, CancellationToken.None).GetAwaiter().GetResult();

            if (resumedRun.Status == RunStatus.Completed)
            {
                AnsiConsole.MarkupLine($"[green]✓[/] Resume completed successfully for run {settings.RunId}");
                return 0;
            }
            else
            {
                AnsiConsole.MarkupLine($"[red]✗[/] Resume failed at phase {resumedRun.CurrentPhase}");
                return 1;
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Resume command failed");
            AnsiConsole.MarkupLine($"[red]✗[/] Resume command failed: {ex.Message}");
            return 1;
        }
    }
}



