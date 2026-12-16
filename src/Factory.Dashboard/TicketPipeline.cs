namespace Factory.Dashboard;

using System.Diagnostics;
using System.Text.Json;
using Factory.CLI.Commands;
using Factory.Core;
using Factory.Core.Abstractions;
using Factory.Core.Models;
using Factory.Core.Services;
using Factory.Git;
using Factory.Integrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

internal sealed class TicketPipeline
{
    private static readonly SemaphoreSlim _gate = new(1, 1);
    private readonly DashboardPaths _paths;
    private readonly IConfiguration _config;
    private readonly ILogger<TicketPipeline> _logger;

    public TicketPipeline(
        DashboardPaths paths,
        IConfiguration config,
        ILogger<TicketPipeline> logger)
    {
        _paths = paths;
        _config = config;
        _logger = logger;
    }

    public async Task RunAsync(TicketJob ticket, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        var previousProvider = ServiceProviderHolder.Provider;
        try
        {
            var services = new ServiceCollection();
            services.AddLogging();
            var repoContext = new RepoContext(ticket.Repo, ReadOnly: !ticket.AllowWrites);
            DashboardServiceRegistrar.AddFactoryServices(services, _paths, repoContext, _config);
            using var sp = services.BuildServiceProvider();
            ServiceProviderHolder.Provider = sp;

            var stateStore = sp.GetRequiredService<IStateStore>();
            var artifactStore = sp.GetRequiredService<IArtifactStore>();
            var publisher = new ArtifactPublisher(_paths, repoContext);

            if (!await RunSpecAsync(ticket, stateStore, artifactStore, publisher, cancellationToken) ||
                !await RunCommandPhaseAsync(ticket, RunPhase.Plan, stateStore, artifactStore, publisher, () => new PlanCommand().Execute(null!, new PlanSettings { FeatureId = ticket.Id, Offline = ticket.Offline }), cancellationToken) ||
                !await RunDesignPhaseAsync(ticket, stateStore, artifactStore, publisher, cancellationToken) ||
                !await RunEnlatadoBaseAsync(ticket, stateStore, cancellationToken) ||
                !await RunCommandPhaseAsync(ticket, RunPhase.Build, stateStore, artifactStore, publisher, () => new BuildCommand().Execute(null!, new BuildSettings { FeatureId = ticket.Id, Offline = ticket.Offline }), cancellationToken) ||
                !await RunReviewAsync(ticket, stateStore, artifactStore, publisher, cancellationToken) ||
                !await RunCommandPhaseAsync(ticket, RunPhase.Verify, stateStore, artifactStore, publisher, () => new VerifyCommand().Execute(null!, new VerifySettings { FeatureId = ticket.Id, Offline = ticket.Offline }), cancellationToken) ||
                !await RunShipAsync(ticket, stateStore, artifactStore, publisher, cancellationToken) ||
                !await RunCommandPhaseAsync(ticket, RunPhase.Learn, stateStore, artifactStore, publisher, () => new LearnCommand().Execute(null!, new LearnSettings { FeatureId = ticket.Id, Offline = ticket.Offline }), cancellationToken))
            {
                return;
            }

            ticket.Complete();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Dashboard pipeline failed for ticket {TicketId}", ticket.Id);
            var services = new ServiceCollection();
            services.AddLogging();
            var repoContext = new RepoContext(ticket.Repo, ReadOnly: !ticket.AllowWrites);
            DashboardServiceRegistrar.AddFactoryServices(services, _paths, repoContext, _config);
            using var sp = services.BuildServiceProvider();
            var stateStore = sp.GetRequiredService<IStateStore>();
            await MarkRunFailedAsync(ticket, stateStore, cancellationToken);
            ticket.FailPhase(ticket.Detail().Current.Phase, ex.Message);
        }
        finally
        {
            ServiceProviderHolder.Provider = previousProvider;
            _gate.Release();
        }
    }

    private async Task<bool> RunSpecAsync(TicketJob ticket, IStateStore stateStore, IArtifactStore artifactStore, ArtifactPublisher publisher, CancellationToken cancellationToken)
    {
        const string phaseName = "Spec";
        ticket.BeginPhase(phaseName);
        var stopwatch = Stopwatch.StartNew();
        var exitCode = await Task.Run(() => new SpecCommand().Execute(null!, new SpecSettings
        {
            Ticket = ticket.Ticket,
            Title = ticket.Title,
            FeatureId = ticket.Id,
            Offline = ticket.Offline,
            Description = ticket.Description,
            Mode = ticket.Mode
        }));

        if (exitCode != 0)
        {
            return await FailPhaseAsync(ticket, stateStore, phaseName, $"Spec terminó con código {exitCode}.", cancellationToken);
        }

        var run = await FindRunAsync(ticket, stateStore, cancellationToken);
        ticket.SetRunId(run.Id);
        await stateStore.UpdateRunAsync(run with { Status = RunStatus.Running }, cancellationToken);

        return await CompletePhaseAsync(ticket, stateStore, artifactStore, publisher, RunPhase.Spec, stopwatch, cancellationToken);
    }

    private async Task<bool> RunDesignPhaseAsync(TicketJob ticket, IStateStore stateStore, IArtifactStore artifactStore, ArtifactPublisher publisher, CancellationToken cancellationToken)
    {
        bool skipApprovalWait = ticket.Offline || ticket.Mode.Equals("base", StringComparison.OrdinalIgnoreCase);
        
        ticket.BeginPhase("Design");
        var stopwatch = Stopwatch.StartNew();

        // Run the Design phase via DesignCommand (always run to get manifest)
        var exitCode = await Task.Run(() => new DesignCommand().Execute(null!, new DesignSettings
        {
            Ticket = ticket.Ticket,
            FeatureId = ticket.Id,
            Title = ticket.Title,
            Description = ticket.Description,
            Mode = ticket.Mode,
            Offline = ticket.Offline,
            RunId = ticket.RunId
        }));

        if (exitCode != 0)
        {
            return await FailPhaseAsync(ticket, stateStore, "Design", $"Design terminó con código {exitCode}.", cancellationToken);
        }

        // Check if we have a run and it produced design artifacts
        string manifestStatus = "unknown";
        string[] screens = [];
        string[] images = [];
        int? graves = null, medias = null, leves = null;
        string[] caidosAuditors = [];

        if (ticket.RunId is not null)
        {
            var run = await stateStore.GetRunAsync(ticket.RunId, cancellationToken);
            if (run is not null)
            {
                var phaseResult = await stateStore.GetPhaseResultAsync(ticket.RunId, RunPhase.Design, cancellationToken);
                if (phaseResult is { Success: true, Artifacts: not null })
                {
                    void ReadManifest(Dictionary<string, object> artifacts)
                    {
                        manifestStatus = artifacts.GetValueOrDefault("status")?.ToString() ?? "unknown";
                        screens = (artifacts.GetValueOrDefault("screens") as string[]) ?? [];
                        images = (artifacts.GetValueOrDefault("images") as string[]) ?? [];
                    
                        if (artifacts.TryGetValue("audit", out var auditObj) && auditObj is not null)
                        {
                            // Parse audit info
                            var auditJson = JsonSerializer.Serialize(auditObj);
                            var auditInfo = JsonSerializer.Deserialize<JsonElement>(auditJson);
                            if (auditInfo.TryGetProperty("Graves", out var gravesProp)) graves = gravesProp.GetInt32();
                            if (auditInfo.TryGetProperty("Medias", out var mediasProp)) medias = mediasProp.GetInt32();
                            if (auditInfo.TryGetProperty("Leves", out var levesProp)) leves = levesProp.GetInt32();
                            if (auditInfo.TryGetProperty("CaidosAuditors", out var caidosProp) && caidosProp.ValueKind == JsonValueKind.Array)
                            {
                                caidosAuditors = caidosProp.EnumerateArray().Select(x => x.GetString() ?? "").ToArray();
                            }
                        }
                    }

                    ReadManifest(phaseResult.Artifacts);

                    if (!skipApprovalWait && (manifestStatus == "generated" || manifestStatus == "manual"))
                    {
                        // Set ticket to awaiting_design state
                        ticket.SetAwaitingDesign();
                        
                        // Wait for approval or changes
                        var decision = await WaitForDesignReleasingGateAsync(ticket, cancellationToken);
                        
                        if (!decision.Approved)
                        {
                            // User requested changes - re-run design with the comment
                            var comment = decision.Comment ?? "";
                            var feedback = string.IsNullOrWhiteSpace(comment)
                                ? ticket.Description
                                : $"{ticket.Description}\n\nCambios pedidos por el usuario: {comment}";
                            var reRunExitCode = await Task.Run(() => new DesignCommand().Execute(null!, new DesignSettings
                            {
                                Ticket = ticket.Ticket,
                                FeatureId = ticket.Id,
                                Title = ticket.Title,
                                Description = feedback,
                                Mode = ticket.Mode,
                                Offline = ticket.Offline,
                                RunId = ticket.RunId
                            }));
                            
                            if (reRunExitCode != 0)
                            {
                                return await FailPhaseAsync(ticket, stateStore, "Design", $"Design re-run terminó con código {reRunExitCode}.", cancellationToken);
                            }
                            
                            // Recargar el manifest del rerun: pantallas/auditoría pueden haber cambiado
                            var rerunResult = await stateStore.GetPhaseResultAsync(ticket.RunId, RunPhase.Design, cancellationToken);
                            if (rerunResult is { Success: true, Artifacts: not null })
                            {
                                ReadManifest(rerunResult.Artifacts);
                            }

                            // Wait for approval again
                            ticket.SetAwaitingDesign();
                            var secondDecision = await WaitForDesignReleasingGateAsync(ticket, cancellationToken);
                            
                            if (!secondDecision.Approved)
                            {
                                // User requested changes again - mark as failed
                                ticket.FailPhase("Design", "Diseño rechazado tras dos revisiones");
                                return false;
                            }
                        }
                    }
                }
            }
        }

        // Update design info with manifest status before completing phase
        ticket.UpdateDesignInfoFromManifest(manifestStatus, screens, images, graves, medias, leves, caidosAuditors);

        return await CompletePhaseAsync(ticket, stateStore, artifactStore, publisher, RunPhase.Design, stopwatch, cancellationToken);
    }

    // Esperar la aprobación no debe frenar a los demás tickets: se suelta el gate y se retoma después.
    private static async Task<DesignDecision> WaitForDesignReleasingGateAsync(TicketJob ticket, CancellationToken cancellationToken)
    {
        var provider = ServiceProviderHolder.Provider;
        _gate.Release();
        try
        {
            return await ticket.WaitForDesignAsync(cancellationToken);
        }
        finally
        {
            await _gate.WaitAsync(CancellationToken.None);
            ServiceProviderHolder.Provider = provider;
        }
    }

    // Antes de Build: copia EnlatadoLimpio (rama main, o master en clones viejos) al repo del ticket con los módulos del combo elegido.
    private async Task<bool> RunEnlatadoBaseAsync(TicketJob ticket, IStateStore stateStore, CancellationToken cancellationToken)
    {
        if (!ticket.AllowWrites || (ticket.Combo is null && ticket.Marca is null))
        {
            return true;
        }

        try
        {
            if (ticket.Combo is not null)
            {
                var combo = EnlatadoBase.Cargar(_paths.CombosManifest).First(c => c.Id == ticket.Combo);
                var origen = _config["Factory:EnlatadoPath"] ?? _paths.DefaultEnlatadoPath;
                await EnlatadoBase.CopiarAsync(origen, ticket.Repo, combo, cancellationToken);
                EnlatadoBase.AplicarRubro(Path.Combine(ticket.Repo, "src", "Api", "appsettings.json"), $"{ticket.Title} {ticket.Description}");
            }

            // Sin enlatado igual se aplican la marca y los datos del cliente.
            if (ticket.Marca is not null)
            {
                EnlatadoBase.AplicarMarca(ticket.Repo, ticket.Marca);
            }

            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return await FailPhaseAsync(ticket, stateStore, "Build", $"No se pudo copiar el enlatado base: {ex.Message}", cancellationToken);
        }
    }

    private async Task<bool> RunReviewAsync(TicketJob ticket, IStateStore stateStore, IArtifactStore artifactStore, ArtifactPublisher publisher, CancellationToken cancellationToken)
    {
        string? inputPath = null;
        if (ticket.Offline)
        {
            inputPath = await artifactStore.SaveAsync(
                RequireRunId(ticket),
                "review",
                ".dashboard-no-findings.json",
                "[]",
                cancellationToken);
        }

        return await RunCommandPhaseAsync(
            ticket,
            RunPhase.Review,
            stateStore,
            artifactStore,
            publisher,
            () => new ReviewCommand().Execute(null!, new ReviewSettings
            {
                FeatureId = ticket.Id,
                Offline = ticket.Offline,
                InputPath = inputPath
            }),
            cancellationToken);
    }

    private async Task<bool> RunShipAsync(TicketJob ticket, IStateStore stateStore, IArtifactStore artifactStore, ArtifactPublisher publisher, CancellationToken cancellationToken)
    {
        if (ticket.Offline)
        {
            await artifactStore.SaveAsync(RequireRunId(ticket), "ship", "qa-notes.md", string.Empty, cancellationToken);
        }

        return await RunCommandPhaseAsync(
            ticket,
            RunPhase.Ship,
            stateStore,
            artifactStore,
            publisher,
            () => new ShipCommand().Execute(null!, new ShipSettings { FeatureId = ticket.Id, Offline = ticket.Offline }),
            cancellationToken);
    }

    private async Task<bool> RunCommandPhaseAsync(
        TicketJob ticket,
        RunPhase phase,
        IStateStore stateStore,
        IArtifactStore artifactStore,
        ArtifactPublisher publisher,
        Func<int> command,
        CancellationToken cancellationToken)
    {
        var phaseName = phase.ToString();
        ticket.BeginPhase(phaseName);
        var stopwatch = Stopwatch.StartNew();
        var exitCode = await Task.Run(command);

        if (exitCode != 0)
        {
            return await FailPhaseAsync(ticket, stateStore, phaseName, $"{phaseName} terminó con código {exitCode}.", cancellationToken);
        }

        return await CompletePhaseAsync(ticket, stateStore, artifactStore, publisher, phase, stopwatch, cancellationToken);
    }

    private async Task<bool> CompletePhaseAsync(
        TicketJob ticket,
        IStateStore stateStore,
        IArtifactStore artifactStore,
        ArtifactPublisher publisher,
        RunPhase phase,
        Stopwatch stopwatch,
        CancellationToken cancellationToken)
    {
        stopwatch.Stop();
        var runId = RequireRunId(ticket);
        var result = await stateStore.GetPhaseResultAsync(runId, phase, cancellationToken);
        if (result is { Success: false })
        {
            return await FailPhaseAsync(ticket, stateStore, phase.ToString(), result.ErrorMessage ?? $"{phase} falló.", cancellationToken);
        }

        var files = await publisher.PublishAsync(ticket.Id, runId, phase, ticket.Repo, cancellationToken);
        var duration = result?.Duration ?? stopwatch.Elapsed;
        ticket.CompletePhase(phase.ToString(), Math.Max(0, (long)duration.TotalMilliseconds), files);
        return true;
    }

    private async Task<bool> FailPhaseAsync(
        TicketJob ticket,
        IStateStore stateStore,
        string phase,
        string error,
        CancellationToken cancellationToken)
    {
        await MarkRunFailedAsync(ticket, stateStore, cancellationToken);
        ticket.FailPhase(phase, error);
        return false;
    }

    private async Task<Run> FindRunAsync(TicketJob ticket, IStateStore stateStore, CancellationToken cancellationToken)
    {
        var run = (await stateStore.GetRunsAsync(ticket.Id, ct: cancellationToken)).FirstOrDefault();
        return run ?? throw new InvalidOperationException($"No se creó un run para {ticket.Id}.");
    }

    private async Task MarkRunFailedAsync(TicketJob ticket, IStateStore stateStore, CancellationToken cancellationToken)
    {
        if (ticket.RunId is not { } runId)
        {
            return;
        }

        var run = await stateStore.GetRunAsync(runId, cancellationToken);
        if (run is not null)
        {
            await stateStore.UpdateRunAsync(run with { Status = RunStatus.Failed, CompletedAt = DateTime.UtcNow }, cancellationToken);
        }
    }

    private static string RequireRunId(TicketJob ticket) =>
        ticket.RunId ?? throw new InvalidOperationException($"El ticket {ticket.Id} todavía no tiene run.");
}

internal sealed class ArtifactPublisher
{
    private readonly DashboardPaths _paths;
    private readonly RepoContext _repoContext;

    public ArtifactPublisher(DashboardPaths paths, RepoContext repoContext)
    {
        _paths = paths;
        _repoContext = repoContext;
    }

    public Task<IReadOnlyList<string>> PublishAsync(string ticketId, string runId, RunPhase phase, string repoPath, CancellationToken cancellationToken)
    {
        var sourceDirectory = _repoContext.ReadOnly
            ? Path.Combine(_paths.RunsDirectory, runId, phase.ToString().ToLowerInvariant())
            : Path.Combine(repoPath, "docs", "factory", runId, phase.ToString().ToLowerInvariant());
        var targetDirectory = _paths.GetTicketDirectory(ticketId);
        Directory.CreateDirectory(targetDirectory);

        if (!Directory.Exists(sourceDirectory))
        {
            return Task.FromResult<IReadOnlyList<string>>([]);
        }

        var files = new List<string>();
        foreach (var sourcePath in Directory.EnumerateFiles(sourceDirectory, "*", SearchOption.AllDirectories))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var relativePath = Path.GetRelativePath(sourceDirectory, sourcePath);
            if (Path.GetFileName(relativePath).StartsWith(".dashboard-", StringComparison.Ordinal))
            {
                continue;
            }

            var targetPath = Path.Combine(targetDirectory, relativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);
            File.Copy(sourcePath, targetPath, overwrite: true);
            files.Add(relativePath.Replace('\\', '/'));
        }

        return Task.FromResult<IReadOnlyList<string>>(files.Order(StringComparer.Ordinal).ToArray());
    }
}
