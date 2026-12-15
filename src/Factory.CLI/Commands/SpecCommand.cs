namespace Factory.CLI.Commands;

using System.ComponentModel;

using Factory.Agents;
using Factory.Core;
using Factory.Core.Abstractions;
using Factory.Core.Models;
using Factory.Core.Services;
using Factory.Orchestration;
using Factory.Orchestration.PhaseRunners;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Spectre.Console;
using Spectre.Console.Cli;

public sealed class SpecSettings : BaseSettings
{
    [CommandArgument(0, "<TICKET>")]
    [Description("Ticket identifier (e.g., ENLATADO-123)")]
    public string Ticket { get; set; } = "";

    [CommandOption("--title")]
    [Description("Feature title")]
    public string? Title { get; set; }

    [CommandOption("--id")]
    [Description("Feature ID (auto-generated from ticket if not provided)")]
    public string? FeatureId { get; set; }

    [CommandOption("--description")]
    [Description("Client request description")]
    public string? Description { get; set; }

    [CommandOption("--mode")]
    [Description("Mode (e.g., medida, full)")]
    public string Mode { get; set; } = "medida";
}

public sealed class SpecCommand : BaseCommand<SpecSettings>
{
    public SpecCommand() : base() { }

    public override int Execute(CommandContext context, SpecSettings settings)
    {
        var logger = _services.GetRequiredService<ILogger<SpecCommand>>();

        try
        {
            var featureId = settings.FeatureId ?? GenerateFeatureId(settings.Ticket);
            var title = settings.Title ?? $"Feature from {settings.Ticket}";

            AnsiConsole.MarkupLine($"[bold blue]Running Spec phase for {featureId}[/]");
            AnsiConsole.MarkupLine($"Ticket: {settings.Ticket}");
            AnsiConsole.MarkupLine($"Title: {title}");
            AnsiConsole.MarkupLine($"Offline mode: {settings.Offline}");

            using var scope = _services.CreateScope();
            var stateStore = scope.ServiceProvider.GetRequiredService<IStateStore>();
            var artifactStore = scope.ServiceProvider.GetRequiredService<IArtifactStore>();
            var modelRouter = scope.ServiceProvider.GetService<IModelRouter>();
            var policyEngine = scope.ServiceProvider.GetRequiredService<IPolicyEngine>();
            var loggerFactory = scope.ServiceProvider.GetRequiredService<ILoggerFactory>();
            var repoContext = scope.ServiceProvider.GetRequiredService<RepoContext>();

            // Create run
            var run = stateStore.CreateRunAsync(featureId, repoContext.RepoPath).GetAwaiter().GetResult();
            
            // Save title, description, and mode in run metadata for the spec phase runner
            run = run with { Metadata = new Dictionary<string, object>(run.Metadata) { ["title"] = title, ["description"] = settings.Description ?? "", ["mode"] = settings.Mode } };
            stateStore.UpdateRunAsync(run).GetAwaiter().GetResult();
            
            AnsiConsole.MarkupLine($"[green]✓[/] Created run: {run.Id}");

            // Create spec agent
            var specAgent = Factory.Agents.AgentFactory.CreateSpecAgent(modelRouter, settings.Offline);

            // Create and run spec phase with PromptLibrary from DI
            var prompts = scope.ServiceProvider.GetRequiredService<PromptLibrary>();
            var specRunner = new SpecPhaseRunner(specAgent, artifactStore, loggerFactory.CreateLogger<SpecPhaseRunner>(), prompts);
            var result = specRunner.ExecuteAsync(run, CancellationToken.None).GetAwaiter().GetResult();

            if (result.Success)
            {
                // Update run with spec path
                run = run with { CurrentPhase = RunPhase.Spec, SpecPath = result.OutputPath };
                stateStore.UpdateRunAsync(run).GetAwaiter().GetResult();
                stateStore.SavePhaseResultAsync(run.Id, RunPhase.Spec, result).GetAwaiter().GetResult();

                AnsiConsole.MarkupLine($"[green]✓[/] Spec phase completed successfully");
                AnsiConsole.MarkupLine($"  spec.md: {result.Artifacts.GetValueOrDefault("spec")}");
                AnsiConsole.MarkupLine($"  criteria.json: {result.Artifacts.GetValueOrDefault("criteria")}");
                AnsiConsole.MarkupLine($"  context.json: {result.Artifacts.GetValueOrDefault("context")}");

                // Also copy artifacts to docs/factory/<feature-id>/
                CopyArtifactsToDocs(featureId, artifactStore, run.Id);

                return 0;
            }
            else
            {
                run = run with { Status = RunStatus.Failed, CompletedAt = DateTime.UtcNow };
                stateStore.UpdateRunAsync(run).GetAwaiter().GetResult();
                AnsiConsole.MarkupLine($"[red]✗[/] Spec phase failed: {result.ErrorMessage}");
                return 1;
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Spec command failed");
            AnsiConsole.MarkupLine($"[red]✗[/] Spec command failed: {ex.Message}");
            return 1;
        }
    }

    private string GenerateFeatureId(string ticket)
    {
        return ticket.Replace("-", "").ToLowerInvariant();
    }

    private void CopyArtifactsToDocs(string featureId, IArtifactStore artifactStore, string runId)
    {
        var docsPath = Path.Combine(AppContext.BaseDirectory, "docs", "factory", featureId);
        Directory.CreateDirectory(docsPath);

        var artifacts = new[] { "spec.md", "criteria.json", "context.json" };
        foreach (var artifact in artifacts)
        {
            var content = artifactStore.LoadAsync(runId, "spec", artifact, CancellationToken.None).GetAwaiter().GetResult();
            if (content != null)
            {
                var destPath = Path.Combine(docsPath, artifact);
                File.WriteAllText(destPath, content);
            }
        }
    }
}



