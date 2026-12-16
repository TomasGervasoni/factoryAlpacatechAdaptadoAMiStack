using Factory.Core;
using Factory.Core.Abstractions;
using Factory.Core.Services;
using Factory.Dashboard;
using Factory.Git;
using Factory.Integrations;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using System.Runtime.InteropServices;
using System.Text.Json;

const string dashboardUrl = "http://127.0.0.1:5080";

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.UseUrls(dashboardUrl);
// Seguridad (DNS rebinding): el panel no tiene login y puede escribir en tu disco, así que solo acepta
// pedidos dirigidos a 127.0.0.1 o localhost. Una página web con otro dominio que apunte a 127.0.0.1
// manda "Host: su-dominio" y ASP.NET Core la rechaza con 400 (filtro de hosts que viene incluido).
builder.Configuration["AllowedHosts"] = "127.0.0.1;localhost";

var paths = DashboardPaths.Create(builder.Environment.ContentRootPath);
Directory.CreateDirectory(paths.DataDirectory);
Directory.CreateDirectory(paths.RunsDirectory);
Directory.CreateDirectory(paths.DocsRoot);
// Referencias inbox data directory
Directory.CreateDirectory(Path.Combine(paths.DataDirectory, "referencias"));

var repo = new RepoContext(paths.RepositoryRoot);
builder.Services.AddSingleton(paths);
builder.Services.AddSingleton<TicketStore>();
builder.Services.AddSingleton<TicketPipeline>();
builder.Services.AddSingleton<ReferenceInbox>();
DashboardServiceRegistrar.AddFactoryServices(builder.Services, paths, repo, builder.Configuration);

var app = builder.Build();
ServiceProviderHolder.Provider = app.Services;

app.UseDefaultFiles();
app.UseStaticFiles();

app.MapPost("/api/tickets", CreateTicket);
app.MapGet("/api/enlatado/combos", (DashboardPaths paths) => Results.Ok(EnlatadoBase.Cargar(paths.CombosManifest)));
app.MapPost("/api/datos/columnas", (ColumnasRequest? req) =>
{
    if (string.IsNullOrWhiteSpace(req?.Carpeta) || !Directory.Exists(req.Carpeta)) return Results.BadRequest(new { error = "La carpeta no existe." });
    try
    {
        var vista = PlanillaLector.Leer(req.Carpeta);
        return vista is null
            ? Results.BadRequest(new { error = "No encontré una planilla .xlsx o .csv en esa carpeta." })
            : Results.Ok(new { vista.Archivo, campos = EnlatadoBase.CamposDestino, columnas = vista.Columnas });
    }
    catch (Exception ex)
    {
        return Results.BadRequest(new { error = $"No pude leer la planilla: {ex.Message}" });
    }
});
app.MapPost("/api/enlatado/sugerir", (SugerirRequest? req, DashboardPaths paths) =>
{
    var s = EnlatadoBase.Sugerir(EnlatadoBase.Cargar(paths.CombosManifest), req?.Texto);
    return Results.Ok(new { id = s.Combo.Id, porque = s.Porque });
});
app.MapGet("/api/tickets", (TicketStore tickets) => tickets.List());
app.MapGet("/api/tickets/{id}", GetTicket);
app.MapGet("/api/tickets/{id}/files/{**name}", GetFileAsync);

// Design approval endpoints
app.MapPost("/api/tickets/{id}/design/approve", ApproveDesign);
app.MapPost("/api/tickets/{id}/design/changes", RequestDesignChanges);
app.MapGet("/api/tickets/{id}/design/files/{**name}", GetDesignFileAsync);

// Referencias (bandeja de Reels)
app.MapPost("/api/referencias", ReferenceInboxEndpoints.CreateReference);
app.MapGet("/api/referencias", ReferenceInboxEndpoints.ListReferences);
app.MapDelete("/api/referencias/{id}", ReferenceInboxEndpoints.DeleteReference);
app.MapGet("/compartir", ReferenceInboxEndpoints.ShareTarget);

app.Run();

static IResult CreateTicket(
    CreateTicketRequest? request,
    TicketStore tickets,
    TicketPipeline pipeline,
    DashboardPaths paths,
    IHostApplicationLifetime lifetime)
{
    if (request is null || string.IsNullOrWhiteSpace(request.Ticket) || string.IsNullOrWhiteSpace(request.Title))
    {
        return Results.BadRequest(new { error = "ticket and title are required" });
    }

    // Sin carpeta y con escrituras, el sistema va a su propia carpeta en sistemas-clientes/ (se crea al final, ya validado todo).
    var carpetaNuevaCliente = string.IsNullOrWhiteSpace(request.Repo) && request.AllowWrites;
    var repoPath = string.IsNullOrWhiteSpace(request.Repo)
        ? paths.RepositoryRoot
        : Path.GetFullPath(request.Repo);

    if (!carpetaNuevaCliente && !Directory.Exists(repoPath))
    {
        return Results.BadRequest(new { error = $"La carpeta del proyecto no existe: {repoPath}" });
    }

    // Validate mode
    var mode = string.IsNullOrWhiteSpace(request.Mode) ? "medida" : request.Mode.Trim().ToLowerInvariant();
    if (mode != "medida" && mode != "base")
    {
        return Results.BadRequest(new { error = "Modo inválido" });
    }

    var combo = string.IsNullOrWhiteSpace(request.Combo) ? null : request.Combo.Trim();
    if (combo is not null && !EnlatadoBase.Cargar(paths.CombosManifest).Any(c => c.Id == combo))
    {
        return Results.BadRequest(new { error = "Combo de enlatado inválido" });
    }

    // Copiar el enlatado sobre la carpeta de factory mezclaría el producto del cliente con el código de factory.
    if (!carpetaNuevaCliente && request.AllowWrites && combo is not null && CarpetasClientes.EsDeFactory(paths.RepositoryRoot, repoPath))
    {
        return Results.BadRequest(new { error = $"Esa carpeta es parte de factory. Dejá \"Carpeta del proyecto\" vacío y factory crea una para el cliente en {CarpetasClientes.Raiz}/, o elegí una carpeta fuera de factory." });
    }

    if (!string.IsNullOrWhiteSpace(request.DatosPath) && !Directory.Exists(request.DatosPath))
    {
        return Results.BadRequest(new { error = $"La carpeta de datos del cliente no existe: {request.DatosPath}" });
    }

    var mapeoAceptado = request.Mapeo is null ? null : PlanillaLector.InvertirMapeo(request.Mapeo);
    if (!string.IsNullOrWhiteSpace(request.DatosPath) && PlanillaLector.Buscar(request.DatosPath) is not null)
    {
        // La importación no corre hasta que Tomás acepta el mapeo de columnas; sin código y precio no hay importación posible.
        if (mapeoAceptado is null) return Results.BadRequest(new { error = "Revisá y aceptá el mapeo de columnas de la planilla antes de crear el ticket." });
        if (!mapeoAceptado.ContainsKey("codigo") || !mapeoAceptado.ContainsKey("nombre") || !mapeoAceptado.ContainsKey("precio"))
            return Results.BadRequest(new { error = "El mapeo necesita al menos código, nombre y precio." });
    }

    if ((!string.IsNullOrWhiteSpace(request.FaviconBase64) && Decode(request.FaviconBase64) is null) ||
        (!string.IsNullOrWhiteSpace(request.OgBase64) && Decode(request.OgBase64) is null))
    {
        return Results.BadRequest(new { error = "El favicon o la imagen para compartir no se pudo leer." });
    }

    if (!string.IsNullOrWhiteSpace(request.LogoBase64) && Decode(request.LogoBase64) is null)
    {
        return Results.BadRequest(new { error = "El logo no se pudo leer." });
    }

    if (!string.IsNullOrWhiteSpace(request.ColorPrincipal) && !Paleta.EsColor(request.ColorPrincipal))
    {
        return Results.BadRequest(new { error = "El color principal tiene que ser como #7a1f3d." });
    }

    if (!string.IsNullOrWhiteSpace(request.Fuente) && !EnlatadoBase.Fuentes.ContainsKey(request.Fuente))
    {
        return Results.BadRequest(new { error = "Esa fuente no está en el enlatado. Opciones: " + string.Join(", ", EnlatadoBase.Fuentes.Keys) + "." });
    }

    var (metaTitulo, metaDesc) = EnlatadoBase.MetasDesdeRequerimientos(request.Title.Trim(), request.Description);
    var marca = new EnlatadoBase.MarcaCliente(
        Decode(request.FaviconBase64), Path.GetExtension(request.FaviconNombre ?? ""),
        Decode(request.OgBase64), Path.GetExtension(request.OgNombre ?? ""),
        string.IsNullOrWhiteSpace(request.TituloSeo) ? metaTitulo : request.TituloSeo.Trim(),
        string.IsNullOrWhiteSpace(request.DescripcionSeo) ? metaDesc : request.DescripcionSeo.Trim(), string.IsNullOrWhiteSpace(request.DatosPath) ? null : Path.GetFullPath(request.DatosPath), mapeoAceptado,
        string.IsNullOrWhiteSpace(request.NombreMarca) ? null : request.NombreMarca.Trim(),
        Decode(request.LogoBase64), Path.GetExtension(request.LogoNombre ?? ""),
        string.IsNullOrWhiteSpace(request.ColorPrincipal) ? null : request.ColorPrincipal.Trim(),
        string.IsNullOrWhiteSpace(request.Fuente) ? null : request.Fuente,
        new EnlatadoBase.ContactoCliente(request.Whatsapp, request.Email, request.Telefono, request.Direccion));

    if (carpetaNuevaCliente)
    {
        repoPath = CarpetasClientes.Crear(paths.RepositoryRoot, string.IsNullOrWhiteSpace(request.NombreMarca) ? request.Title : request.NombreMarca);
    }

    var ticket = tickets.Create(request.Ticket.Trim(), request.Title.Trim(), request.Offline, repoPath, request.AllowWrites, request.Description, mode, combo, marca);
    _ = Task.Run(() => pipeline.RunAsync(ticket, lifetime.ApplicationStopping));

    return Results.Ok(new { id = ticket.Id });
}

static byte[]? Decode(string? b64)
{
    if (string.IsNullOrWhiteSpace(b64)) return null;
    var i = b64.IndexOf(',');
    try { return Convert.FromBase64String(i >= 0 ? b64[(i + 1)..] : b64); } catch (FormatException) { return null; }
}

static IResult GetTicket(string id, TicketStore tickets)
{
    return tickets.TryGet(id, out var ticket)
        ? Results.Ok(ticket.Detail())
        : Results.NotFound();
}

static async Task<IResult> GetFileAsync(
    string id,
    string? name,
    TicketStore tickets,
    DashboardPaths paths,
    CancellationToken cancellationToken)
{
    if (!tickets.TryGet(id, out _))
    {
        return Results.NotFound();
    }

    if (!paths.TryResolveTicketFile(id, name, out var filePath))
    {
        return Results.BadRequest();
    }

    if (!File.Exists(filePath))
    {
        return Results.NotFound();
    }

    var content = await File.ReadAllTextAsync(filePath, cancellationToken);
    return Results.Text(content, "text/plain; charset=utf-8");
}

static IResult ApproveDesign(
    string id,
    TicketStore tickets,
    TicketPipeline pipeline)
{
    if (!tickets.TryGet(id, out var ticket))
    {
        return Results.NotFound();
    }

    var detail = ticket.Detail();
    if (detail.Current.Phase != "Design" || detail.Current.Part != "Esperando aprobación")
    {
        return Results.StatusCode(409);
    }

    ticket.ResolveDesignWaiter(new DesignDecision(true, null));
    return Results.Ok(new { approved = true });
}

static IResult RequestDesignChanges(
    string id,
    DesignChangesRequest request,
    TicketStore tickets,
    TicketPipeline pipeline)
{
    if (!tickets.TryGet(id, out var ticket))
    {
        return Results.NotFound();
    }

    var detail = ticket.Detail();
    if (detail.Current.Phase != "Design" || detail.Current.Part != "Esperando aprobación")
    {
        return Results.StatusCode(409);
    }

    ticket.ResolveDesignWaiter(new DesignDecision(false, request.Comment));
    return Results.Ok(new { changesRequested = true, comment = request.Comment });
}

static async Task<IResult> GetDesignFileAsync(
    string id,
    string? name,
    TicketStore tickets,
    DashboardPaths paths,
    CancellationToken cancellationToken)
{
    if (!tickets.TryGet(id, out _))
    {
        return Results.NotFound();
    }

    if (string.IsNullOrWhiteSpace(name) || Path.IsPathRooted(name) || name.Contains(':', StringComparison.Ordinal))
    {
        return Results.BadRequest();
    }

    // Only allow files from the design folder
    var segments = name.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
    if (segments.Length == 0 || segments.Any(segment => segment is "." or ".."))
    {
        return Results.BadRequest();
    }

    var ticketDirectory = Path.GetFullPath(paths.GetTicketDirectory(id));
    var designDirectory = Path.Combine(ticketDirectory, "design");
    
    if (!Directory.Exists(designDirectory))
    {
        return Results.NotFound();
    }

    var candidate = Path.GetFullPath(Path.Combine(designDirectory, Path.Combine(segments)));
    var prefix = designDirectory.EndsWith(Path.DirectorySeparatorChar)
        ? designDirectory
        : designDirectory + Path.DirectorySeparatorChar;

    if (!candidate.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
    {
        return Results.BadRequest();
    }

    if (!File.Exists(candidate))
    {
        return Results.NotFound();
    }

    var content = await File.ReadAllTextAsync(candidate, cancellationToken);
    
    var extension = Path.GetExtension(candidate).ToLowerInvariant();
    var contentType = extension switch
    {
        ".html" => "text/html; charset=utf-8",
        ".css" => "text/css; charset=utf-8",
        ".js" => "application/javascript; charset=utf-8",
        ".png" => "image/png",
        ".jpg" or ".jpeg" => "image/jpeg",
        ".svg" => "image/svg+xml",
        _ => "text/plain; charset=utf-8"
    };

    return Results.Text(content, contentType);
}

internal sealed record DesignChangesRequest(string? Comment);

internal sealed class AllowAllPolicyEngine : IPolicyEngine
{
    public Task<PolicyDecision> EvaluateAsync(string policy, object input, CancellationToken ct = default) =>
        Task.FromResult(new PolicyDecision(true, [], new()));

    public Task<PolicyDecision> EvaluateAsync(string policy, string inputJson, CancellationToken ct = default) =>
        Task.FromResult(new PolicyDecision(true, [], new()));

    public Task<bool> IsAllowedAsync(string agent, string action, object resource, CancellationToken ct = default) =>
        Task.FromResult(true);
}

internal static class DashboardServiceRegistrar
{
    public static void AddFactoryServices(IServiceCollection services, DashboardPaths paths, RepoContext repo, IConfiguration config)
    {
        var promptsPath = config["Factory:PromptsPath"] ?? PromptLibrary.FindRoot(AppContext.BaseDirectory);
        services.AddSingleton(new PromptLibrary(promptsPath));

        services.AddSingleton(repo);
        services.AddSingleton<IStateStore>(_ => new SqliteStateStore(paths.DatabasePath));

        if (repo.ReadOnly)
        {
            services.AddSingleton<IArtifactStore>(_ => new FileArtifactStore(paths.RunsDirectory));
            services.AddSingleton<IGitService>(sp =>
            {
                var logger = sp.GetService<ILogger<ReadOnlyGitService>>();
                return new ReadOnlyGitService(new GitService(repo.RepoPath), logger);
            });
        }
        else
        {
            services.AddSingleton<IArtifactStore>(_ => new FileArtifactStore(Path.Combine(repo.RepoPath, "docs", "factory")));
            services.AddSingleton<IGitService>(_ => new GitService(repo.RepoPath));
        }

        services.AddSingleton<IPolicyEngine, AllowAllPolicyEngine>();
        services.AddSingleton<IModelRouter>(_ => new ModelRouter(config));
        services.AddHttpClient<IGitHubClient, GitHubClient>();
        services.AddHttpClient<ILinearClient, LinearClient>();

        // Sin esto la fase Design fallaba en el dashboard ("No service for type IStitchClient").
        var stitchApiKey = config["STITCH_API_KEY"] ?? config["Factory:StitchApiKey"];
        services.AddSingleton<Factory.Integrations.Stitch.IStitchClient>(_ => new Factory.Integrations.Stitch.StitchCliClient(
            stitchApiKey,
            (psi, ct) =>
            {
                using var process = System.Diagnostics.Process.Start(psi);
                if (process == null) return Task.FromResult((Exit: -1, Out: "", Err: "Failed to start process"));
                var outTask = process.StandardOutput.ReadToEndAsync();
                var errTask = process.StandardError.ReadToEndAsync();
                Task.WaitAll(outTask, errTask, process.WaitForExitAsync(ct));
                return Task.FromResult((Exit: process.ExitCode, Out: outTask.Result, Err: errTask.Result));
            }));
    }
}

internal sealed record SugerirRequest(string? Texto);
internal sealed record ColumnasRequest(string? Carpeta);
