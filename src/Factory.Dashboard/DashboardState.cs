using Factory.Core.Services;
namespace Factory.Dashboard;

using System.Collections.Concurrent;

internal sealed class DashboardPaths
{
    public string CombosManifest { get; }

    public string DefaultEnlatadoPath => Path.GetFullPath(Path.Combine(RepositoryRoot, "..", "..", "EnlatadoLimpio"));

    private DashboardPaths(string repositoryRoot)
    {
        RepositoryRoot = repositoryRoot;
        DataDirectory = Path.Combine(repositoryRoot, "data");
        RunsDirectory = Path.Combine(DataDirectory, "runs");
        CombosManifest = Path.Combine(repositoryRoot, "templates", "enlatado-combos.json");
        DatabasePath = Path.Combine(DataDirectory, "factory.db");
        DocsRoot = Path.Combine(repositoryRoot, "docs", "factory");
    }

    public string RepositoryRoot { get; }
    public string DataDirectory { get; }
    public string RunsDirectory { get; }
    public string DatabasePath { get; }
    public string DocsRoot { get; }

    public static DashboardPaths Create(string contentRoot)
    {
        foreach (var start in new[] { Directory.GetCurrentDirectory(), contentRoot, AppContext.BaseDirectory })
        {
            var root = FindRepositoryRoot(start);
            if (root is not null)
            {
                return new DashboardPaths(root);
            }
        }

        return new DashboardPaths(Path.GetFullPath(Directory.GetCurrentDirectory()));
    }

    public string GetTicketDirectory(string id) => Path.Combine(DocsRoot, id);

    public bool TryResolveTicketFile(string id, string? name, out string filePath)
    {
        filePath = string.Empty;
        if (string.IsNullOrWhiteSpace(name) || Path.IsPathRooted(name) || name.Contains(':', StringComparison.Ordinal))
        {
            return false;
        }

        var segments = name.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0 || segments.Any(segment => segment is "." or ".."))
        {
            return false;
        }

        var ticketDirectory = Path.GetFullPath(GetTicketDirectory(id));
        var candidate = Path.GetFullPath(Path.Combine(ticketDirectory, Path.Combine(segments)));
        var prefix = ticketDirectory.EndsWith(Path.DirectorySeparatorChar)
            ? ticketDirectory
            : ticketDirectory + Path.DirectorySeparatorChar;

        if (!candidate.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        filePath = candidate;
        return true;
    }

    private static string? FindRepositoryRoot(string start)
    {
        for (var current = new DirectoryInfo(Path.GetFullPath(start)); current is not null; current = current.Parent)
        {
            if (File.Exists(Path.Combine(current.FullName, "Factory.sln")))
            {
                return current.FullName;
            }
        }

        return null;
    }
}

internal sealed class TicketStore
{
    private readonly ConcurrentDictionary<string, TicketJob> _tickets = new(StringComparer.OrdinalIgnoreCase);
    private readonly DashboardPaths _paths;

    public TicketStore(DashboardPaths paths)
    {
        _paths = paths;
    }

    public TicketJob Create(string ticket, string title, bool offline, string repo, bool allowWrites, string? description = null, string? mode = null, string? combo = null, EnlatadoBase.MarcaCliente? marca = null)
    {
        var baseId = NormalizeId(ticket);

        for (var suffix = 1; ; suffix++)
        {
            var id = suffix == 1 ? baseId : $"{baseId}-{suffix}";
            if (_tickets.ContainsKey(id) || Directory.Exists(_paths.GetTicketDirectory(id)))
            {
                continue;
            }

            var job = new TicketJob(id, ticket, title, offline, repo, allowWrites, description, mode, combo, marca);
            if (_tickets.TryAdd(id, job))
            {
                return job;
            }
        }
    }

    public bool TryGet(string id, out TicketJob ticket) => _tickets.TryGetValue(id, out ticket!);

    public IReadOnlyList<TicketListItem> List() => _tickets.Values
        .OrderByDescending(ticket => ticket.StartedAt)
        .Select(ticket => ticket.Summary())
        .ToArray();

    private static string NormalizeId(string ticket)
    {
        var normalized = new string(ticket
            .Where(char.IsLetterOrDigit)
            .Select(char.ToLowerInvariant)
            .ToArray());

        return string.IsNullOrEmpty(normalized) ? "ticket" : normalized;
    }
}

internal sealed class TicketJob
{
    private static readonly string[] PhaseNames = ["Spec", "Plan", "Design", "Build", "Review", "Verify", "Ship", "Learn"];
    private readonly object _gate = new();
    private readonly Dictionary<string, TicketPhase> _phases = PhaseNames.ToDictionary(
        phase => phase,
        _ => new TicketPhase("waiting", "En espera", null, null, []),
        StringComparer.Ordinal);
    private string? _runId;
    private string _status = "running";
    private string _currentPhase = "Spec";
    private string _currentPart = "En cola";
    private TaskCompletionSource<DesignDecision>? _designWaiter;

    public TicketJob(string id, string ticket, string title, bool offline, string repo, bool allowWrites, string? description = null, string? mode = null, string? combo = null, EnlatadoBase.MarcaCliente? marca = null)
    {
        Id = id;
        Ticket = ticket;
        Title = title;
        Offline = offline;
        Repo = repo;
        AllowWrites = allowWrites;
        StartedAt = DateTime.UtcNow;
        Description = string.IsNullOrWhiteSpace(description) ? null : description.Trim();
        Combo = string.IsNullOrWhiteSpace(combo) ? null : combo.Trim();
        Marca = marca;
        Mode = string.IsNullOrWhiteSpace(mode) ? "medida" : mode.Trim().ToLowerInvariant();
    }

    public string Id { get; }
    public string Ticket { get; }
    public string Title { get; }
    public bool Offline { get; }
    public string Repo { get; }
    public bool AllowWrites { get; }
    public DateTime StartedAt { get; }
    public string? Description { get; }
    public string Mode { get; }
    public string? Combo { get; }
    public EnlatadoBase.MarcaCliente? Marca { get; }

    public string? RunId
    {
        get
        {
            lock (_gate)
            {
                return _runId;
            }
        }
    }

    public void SetRunId(string runId)
    {
        lock (_gate)
        {
            _runId = runId;
        }
    }

    public void BeginPhase(string phase)
    {
        lock (_gate)
        {
            _status = "running";
            _currentPhase = phase;
            _currentPart = RunningPart(phase);
            _phases[phase] = new TicketPhase("running", _currentPart, null, null, []);
        }
    }

    public void CompletePhase(string phase, long durationMs, IReadOnlyList<string> files)
    {
        lock (_gate)
        {
            _currentPhase = phase;
            _currentPart = "Completado";
            _phases[phase] = new TicketPhase("ok", "Completado", durationMs, null, files);
        }
    }

    public void FailPhase(string phase, string error)
    {
        lock (_gate)
        {
            _status = "failed";
            _currentPhase = phase;
            _currentPart = "Falló";
            _phases[phase] = new TicketPhase("failed", "Falló", null, error, []);
        }
    }

    public void Complete()
    {
        lock (_gate)
        {
            _status = "ok";
            _currentPhase = "Learn";
            _currentPart = "Completado";
        }
    }

    public void SetAwaitingDesign()
    {
        lock (_gate)
        {
            _status = "awaiting_design";
            _currentPhase = "Design";
            _currentPart = "Esperando aprobación";
            _phases["Design"] = new TicketPhase("awaiting", "Esperando aprobación", null, null, []);
            _designWaiter = new TaskCompletionSource<DesignDecision>(TaskCreationOptions.RunContinuationsAsynchronously);
        }
    }

    public Task<DesignDecision> WaitForDesignAsync(CancellationToken cancellationToken)
    {
        TaskCompletionSource<DesignDecision>? waiter;
        lock (_gate)
        {
            waiter = _designWaiter;
        }
        if (waiter is null)
        {
            return Task.FromResult(new DesignDecision(false, "No design approval pending"));
        }

        cancellationToken.Register(() => waiter.TrySetCanceled(cancellationToken));
        return waiter.Task;
    }

    public void ResolveDesignWaiter(DesignDecision decision)
    {
        lock (_gate)
        {
            _designWaiter?.TrySetResult(decision);
            _designWaiter = null;
        }
    }

    public TicketListItem Summary()
    {
        lock (_gate)
        {
            return new TicketListItem(Id, Ticket, Title, Offline, _currentPhase, _status, StartedAt, Repo, AllowWrites, Description, Mode);
        }
    }

    public TicketDetail Detail()
    {
        lock (_gate)
        {
            var phases = PhaseNames
                .Select(name => _phases[name].Snapshot(name))
                .ToArray();
            
            DesignInfo? designInfo = null;
            if (_phases.TryGetValue("Design", out var designPhase))
            {
                // Try to get manifest status from artifact store if available
                // For now, use phase status but note that manifest may have different status
                designInfo = new DesignInfo(
                    designPhase.Status,
                    designPhase.Files.Where(f => f.EndsWith(".html")).ToArray(),
                    designPhase.Files.Where(f => f.EndsWith(".png") || f.EndsWith(".jpg") || f.EndsWith(".jpeg")).ToArray(),
                    null, null, null, []);
            }
            
            return new TicketDetail(
                Id,
                Ticket,
                Title,
                Offline,
                StartedAt,
                new TicketCurrent(_currentPhase, _currentPart),
                phases,
                Repo,
                AllowWrites,
                Description,
                Mode,
                designInfo);
        }
    }

    // Called by pipeline after design phase completes to update design info with manifest status
    public void UpdateDesignInfoFromManifest(string manifestStatus, string[] screens, string[] images, int? graves, int? medias, int? leves, string[] caidosAuditors)
    {
        lock (_gate)
        {
            if (_phases.TryGetValue("Design", out var designPhase))
            {
                // Update the phase status to match manifest for skipped/manual statuses
                string phaseStatus = designPhase.Status;
                if (manifestStatus == "skipped" || manifestStatus == "manual")
                {
                    phaseStatus = manifestStatus;
                }
                _phases["Design"] = new TicketPhase(phaseStatus, designPhase.Part, designPhase.DurationMs, designPhase.Error, designPhase.Files);
            }
        }
    }

    private static string RunningPart(string phase) => phase switch
    {
        "Spec" => "Generando especificación",
        "Plan" => "Armando plan",
        "Design" => "Generando diseño",
        "Build" => "Ejecutando tareas",
        "Review" => "Revisando cambios",
        "Verify" => "Verificando criterios",
        "Ship" => "Preparando entrega",
        "Learn" => "Extrayendo aprendizajes",
        _ => "Ejecutando"
    };

    private sealed record TicketPhase(string Status, string Part, long? DurationMs, string? Error, IReadOnlyList<string> Files)
    {
        public TicketPhaseDetail Snapshot(string name) => new(name, Status, Part, DurationMs, Error, Files);
    }
}

internal sealed record CreateTicketRequest(string? Ticket, string? Title, bool Offline, string? Repo, bool AllowWrites = false, string? Description = null, string? Mode = null, string? Combo = null, string? FaviconBase64 = null, string? FaviconNombre = null, string? OgBase64 = null, string? OgNombre = null, string? DatosPath = null, string? TituloSeo = null, string? DescripcionSeo = null, Dictionary<string, string?>? Mapeo = null,
    string? NombreMarca = null, string? LogoBase64 = null, string? LogoNombre = null, string? ColorPrincipal = null, string? Fuente = null, string? Whatsapp = null, string? Email = null, string? Telefono = null, string? Direccion = null);
internal sealed record TicketListItem(string Id, string Ticket, string Title, bool Offline, string CurrentPhase, string Status, DateTime StartedAt, string Repo, bool AllowWrites, string? Description, string? Mode);
internal sealed record TicketDetail(string Id, string Ticket, string Title, bool Offline, DateTime StartedAt, TicketCurrent Current, IReadOnlyList<TicketPhaseDetail> Phases, string Repo, bool AllowWrites, string? Description, string? Mode, DesignInfo? Design);
internal sealed record TicketCurrent(string Phase, string Part);
internal sealed record TicketPhaseDetail(string Name, string Status, string Part, long? DurationMs, string? Error, IReadOnlyList<string> Files);
internal sealed record DesignDecision(bool Approved, string? Comment);
internal sealed record DesignInfo(string Status, string[] Screens, string[] Images, int? AuditGraves, int? AuditMedias, int? AuditLeves, string[] CaidosAuditors);
