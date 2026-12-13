namespace Factory.Dashboard;

using System.Diagnostics;
using Factory.CLI.Commands;
using Factory.Core.Abstractions;
using Factory.Core.Models;
using Microsoft.Extensions.Logging;

internal sealed class TicketPipeline
{
    private readonly IStateStore _stateStore;
    private readonly IArtifactStore _artifactStore;
    private readonly ArtifactPublisher _publisher;
    private readonly ILogger<TicketPipeline> _logger;

    public TicketPipeline(
        IStateStore stateStore,
        IArtifactStore artifactStore,
        ArtifactPublisher publisher,
        ILogger<TicketPipeline> logger)
    {
        _stateStore = stateStore;
        _artifactStore = artifactStore;
        _publisher = publisher;
        _logger = logger;
    }

    public async Task RunAsync(TicketJob ticket, CancellationToken cancellationToken)
    {
        try
        {
            if (!await RunSpecAsync(ticket, cancellationToken) ||
                !await RunCommandPhaseAsync(ticket, RunPhase.Plan, () => new PlanCommand().Execute(null!, new PlanSettings { FeatureId = ticket.Id, Offline = ticket.Offline }), cancellationToken) ||
                !await RunCommandPhaseAsync(ticket, RunPhase.Build, () => new BuildCommand().Execute(null!, new BuildSettings { FeatureId = ticket.Id, Offline = ticket.Offline }), cancellationToken) ||
                !await RunReviewAsync(ticket, cancellationToken) ||
                !await RunCommandPhaseAsync(ticket, RunPhase.Verify, () => new VerifyCommand().Execute(null!, new VerifySettings { FeatureId = ticket.Id, Offline = ticket.Offline }), cancellationToken) ||
                !await RunShipAsync(ticket, cancellationToken) ||
                !await RunCommandPhaseAsync(ticket, RunPhase.Learn, () => new LearnCommand().Execute(null!, new LearnSettings { FeatureId = ticket.Id, Offline = ticket.Offline }), cancellationToken))
            {
                return;
            }

            ticket.Complete();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Dashboard pipeline failed for ticket {TicketId}", ticket.Id);
            await MarkRunFailedAsync(ticket, cancellationToken);
            ticket.FailPhase(ticket.Detail().Current.Phase, ex.Message);
        }
    }

    private async Task<bool> RunSpecAsync(TicketJob ticket, CancellationToken cancellationToken)
    {
        const string phaseName = "Spec";
        ticket.BeginPhase(phaseName);
        var stopwatch = Stopwatch.StartNew();
        var exitCode = await Task.Run(() => new SpecCommand().Execute(null!, new SpecSettings
        {
            Ticket = ticket.Ticket,
            Title = ticket.Title,
            FeatureId = ticket.Id,
            Offline = ticket.Offline
        }));

        if (exitCode != 0)
        {
            return await FailPhaseAsync(ticket, phaseName, $"Spec terminó con código {exitCode}.", cancellationToken);
        }

        var run = await FindRunAsync(ticket, cancellationToken);
        ticket.SetRunId(run.Id);
        await _stateStore.UpdateRunAsync(run with { Status = RunStatus.Running }, cancellationToken);

        return await CompletePhaseAsync(ticket, RunPhase.Spec, stopwatch, cancellationToken);
    }

    private async Task<bool> RunReviewAsync(TicketJob ticket, CancellationToken cancellationToken)
    {
        string? inputPath = null;
        if (ticket.Offline)
        {
            inputPath = await _artifactStore.SaveAsync(
                RequireRunId(ticket),
                "review",
                ".dashboard-no-findings.json",
                "[]",
                cancellationToken);
        }

        return await RunCommandPhaseAsync(
            ticket,
            RunPhase.Review,
            () => new ReviewCommand().Execute(null!, new ReviewSettings
            {
                FeatureId = ticket.Id,
                Offline = ticket.Offline,
                InputPath = inputPath
            }),
            cancellationToken);
    }

    private async Task<bool> RunShipAsync(TicketJob ticket, CancellationToken cancellationToken)
    {
        if (ticket.Offline)
        {
            await _artifactStore.SaveAsync(RequireRunId(ticket), "ship", "qa-notes.md", string.Empty, cancellationToken);
        }

        return await RunCommandPhaseAsync(
            ticket,
            RunPhase.Ship,
            () => new ShipCommand().Execute(null!, new ShipSettings { FeatureId = ticket.Id, Offline = ticket.Offline }),
            cancellationToken);
    }

    private async Task<bool> RunCommandPhaseAsync(
        TicketJob ticket,
        RunPhase phase,
        Func<int> command,
        CancellationToken cancellationToken)
    {
        var phaseName = phase.ToString();
        ticket.BeginPhase(phaseName);
        var stopwatch = Stopwatch.StartNew();
        var exitCode = await Task.Run(command);

        if (exitCode != 0)
        {
            return await FailPhaseAsync(ticket, phaseName, $"{phaseName} terminó con código {exitCode}.", cancellationToken);
        }

        return await CompletePhaseAsync(ticket, phase, stopwatch, cancellationToken);
    }

    private async Task<bool> CompletePhaseAsync(
        TicketJob ticket,
        RunPhase phase,
        Stopwatch stopwatch,
        CancellationToken cancellationToken)
    {
        stopwatch.Stop();
        var runId = RequireRunId(ticket);
        var result = await _stateStore.GetPhaseResultAsync(runId, phase, cancellationToken);
        if (result is { Success: false })
        {
            return await FailPhaseAsync(ticket, phase.ToString(), result.ErrorMessage ?? $"{phase} falló.", cancellationToken);
        }

        var files = await _publisher.PublishAsync(ticket.Id, runId, phase, cancellationToken);
        var duration = result?.Duration ?? stopwatch.Elapsed;
        ticket.CompletePhase(phase.ToString(), Math.Max(0, (long)duration.TotalMilliseconds), files);
        return true;
    }

    private async Task<bool> FailPhaseAsync(
        TicketJob ticket,
        string phase,
        string error,
        CancellationToken cancellationToken)
    {
        await MarkRunFailedAsync(ticket, cancellationToken);
        ticket.FailPhase(phase, error);
        return false;
    }

    private async Task<Run> FindRunAsync(TicketJob ticket, CancellationToken cancellationToken)
    {
        var run = (await _stateStore.GetRunsAsync(ticket.Id, ct: cancellationToken)).FirstOrDefault();
        return run ?? throw new InvalidOperationException($"No se creó un run para {ticket.Id}.");
    }

    private async Task MarkRunFailedAsync(TicketJob ticket, CancellationToken cancellationToken)
    {
        if (ticket.RunId is not { } runId)
        {
            return;
        }

        var run = await _stateStore.GetRunAsync(runId, cancellationToken);
        if (run is not null)
        {
            await _stateStore.UpdateRunAsync(run with { Status = RunStatus.Failed, CompletedAt = DateTime.UtcNow }, cancellationToken);
        }
    }

    private static string RequireRunId(TicketJob ticket) =>
        ticket.RunId ?? throw new InvalidOperationException($"El ticket {ticket.Id} todavía no tiene run.");
}

internal sealed class ArtifactPublisher
{
    private readonly DashboardPaths _paths;

    public ArtifactPublisher(DashboardPaths paths)
    {
        _paths = paths;
    }

    public Task<IReadOnlyList<string>> PublishAsync(string ticketId, string runId, RunPhase phase, CancellationToken cancellationToken)
    {
        var sourceDirectory = Path.Combine(_paths.RunsDirectory, runId, phase.ToString().ToLowerInvariant());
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
