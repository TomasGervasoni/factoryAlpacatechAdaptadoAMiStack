namespace Factory.CLI.Commands;

using System.ComponentModel;
using Factory.Agents;
using Factory.Core;
using Factory.Core.Abstractions;
using Factory.Core.Models;
using Factory.Core.Services;
using Factory.Integrations.Stitch;
using Factory.Orchestration;
using Factory.Orchestration.PhaseRunners;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Spectre.Console;
using Spectre.Console.Cli;

public sealed class DesignSettings : BaseSettings
{
    [CommandArgument(0, "<TICKET>")]
    [Description("Ticket identifier (e.g., ENLATADO-123)")]
    public string Ticket { get; set; } = "";

    [CommandOption("--feature-id")]
    [Description("Feature ID (auto-generated from ticket if not provided)")]
    public string? FeatureId { get; set; }

    [CommandOption("--title")]
    [Description("Feature title")]
    public string? Title { get; set; }

    [CommandOption("--description")]
    [Description("Client request description")]
    public string? Description { get; set; }

    [CommandOption("--mode")]
    [Description("Mode (e.g., medida, base)")]
    public string Mode { get; set; } = "medida";

    [CommandOption("--run-id")]
    [Description("Existing run ID to continue (instead of creating new)")]
    public string? RunId { get; set; }
}

public sealed class DesignCommand : BaseCommand<DesignSettings>
{
    public DesignCommand() : base() { }

    public override int Execute(CommandContext context, DesignSettings settings)
    {
        var logger = _services.GetRequiredService<ILogger<DesignCommand>>();

        try
        {
            var featureId = settings.FeatureId ?? GenerateFeatureId(settings.Ticket);
            var title = settings.Title ?? $"Feature from {settings.Ticket}";

            AnsiConsole.MarkupLine($"[bold blue]Running Design phase for {featureId}[/]");
            AnsiConsole.MarkupLine($"Ticket: {settings.Ticket}");
            AnsiConsole.MarkupLine($"Title: {title}");
            AnsiConsole.MarkupLine($"Mode: {settings.Mode}");
            AnsiConsole.MarkupLine($"Offline mode: {settings.Offline}");

            using var scope = _services.CreateScope();
            var stateStore = scope.ServiceProvider.GetRequiredService<IStateStore>();
            var artifactStore = scope.ServiceProvider.GetRequiredService<IArtifactStore>();
            var modelRouter = scope.ServiceProvider.GetService<IModelRouter>();
            var policyEngine = scope.ServiceProvider.GetRequiredService<IPolicyEngine>();
            var loggerFactory = scope.ServiceProvider.GetRequiredService<ILoggerFactory>();
            var repoContext = scope.ServiceProvider.GetRequiredService<RepoContext>();
            var prompts = scope.ServiceProvider.GetRequiredService<PromptLibrary>();
            var stitchClient = scope.ServiceProvider.GetRequiredService<IStitchClient>();

            Run run;
            if (!string.IsNullOrWhiteSpace(settings.RunId))
            {
                run = stateStore.GetRunAsync(settings.RunId, CancellationToken.None).GetAwaiter().GetResult()
                    ?? throw new InvalidOperationException($"Run {settings.RunId} not found");
            }
            else
            {
                // Create run
                run = stateStore.CreateRunAsync(featureId, repoContext.RepoPath, CancellationToken.None).GetAwaiter().GetResult();

                // Save title, description, and mode in run metadata
                run = run with { Metadata = new Dictionary<string, object>(run.Metadata) { ["title"] = title, ["description"] = settings.Description ?? "", ["mode"] = settings.Mode } };
                stateStore.UpdateRunAsync(run, CancellationToken.None).GetAwaiter().GetResult();
            }

            AnsiConsole.MarkupLine($"[green]✓[/] Run: {run.Id}");

            // Create design agent
            var designAgent = Factory.Agents.AgentFactory.CreateSpecAgent(modelRouter, settings.Offline);

            // Create audit panel runner
            var auditPanel = CreateAuditPanel(scope, prompts, modelRouter, settings.Offline);

            // Create and run design phase
            var designRunner = new DesignPhaseRunner(
                designAgent,
                artifactStore,
                loggerFactory.CreateLogger<DesignPhaseRunner>(),
                prompts,
                stitchClient,
                (auditors, material, ct) => auditPanel.RunAsync(auditors, material, ct),
                settings.Offline,
                repoContext);

            var result = designRunner.ExecuteAsync(run, CancellationToken.None).GetAwaiter().GetResult();

            if (result.Success)
            {
                // Update run with design path
                run = run with { CurrentPhase = RunPhase.Design, SpecPath = result.OutputPath, Status = RunStatus.Running, CompletedAt = null };
                stateStore.UpdateRunAsync(run, CancellationToken.None).GetAwaiter().GetResult();
                stateStore.SavePhaseResultAsync(run.Id, RunPhase.Design, result, CancellationToken.None).GetAwaiter().GetResult();

                AnsiConsole.MarkupLine($"[green]✓[/] Design phase completed successfully");
                AnsiConsole.MarkupLine($"  manifest.json: {result.Artifacts.GetValueOrDefault("manifest")}");
                AnsiConsole.MarkupLine($"  status: {result.Artifacts.GetValueOrDefault("status")}");
                if (result.Artifacts.TryGetValue("screens", out var screens) && screens is string[] screenArray)
                {
                    AnsiConsole.MarkupLine($"  screens: {string.Join(", ", screenArray)}");
                }
                if (result.Artifacts.TryGetValue("images", out var images) && images is string[] imageArray)
                {
                    AnsiConsole.MarkupLine($"  images: {string.Join(", ", imageArray)}");
                }

                return 0;
            }
            else
            {
                run = run with { Status = RunStatus.Failed, CompletedAt = DateTime.UtcNow };
                stateStore.UpdateRunAsync(run, CancellationToken.None).GetAwaiter().GetResult();
                AnsiConsole.MarkupLine($"[red]✗[/] Design phase failed: {result.ErrorMessage}");
                return 1;
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Design command failed");
            AnsiConsole.MarkupLine($"[red]✗[/] Design command failed: {ex.Message}");
            return 1;
        }
    }

    private Factory.Core.Services.AuditPanel CreateAuditPanel(IServiceScope scope, PromptLibrary prompts, IModelRouter? modelRouter, bool offline)
    {
        var retryDelay = new Func<int, TimeSpan>(attempt => attempt switch
        {
            1 => TimeSpan.FromSeconds(2),
            2 => TimeSpan.FromSeconds(4),
            3 => TimeSpan.FromSeconds(8),
            _ => TimeSpan.FromSeconds(8)
        });

        return new Factory.Core.Services.AuditPanel(modelRouter, prompts, maxParallel: 3, retryDelay, offline);
    }

    private string GenerateFeatureId(string ticket)
    {
        return ticket.Replace("-", "").ToLowerInvariant();
    }
}