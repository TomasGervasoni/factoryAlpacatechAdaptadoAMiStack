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
app.MapGet("/api/tickets", (TicketStore tickets) => tickets.List());
app.MapGet("/api/tickets/{id}", GetTicket);
app.MapGet("/api/tickets/{id}/files/{**name}", GetFileAsync);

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

    var repoPath = string.IsNullOrWhiteSpace(request.Repo)
        ? paths.RepositoryRoot
        : Path.GetFullPath(request.Repo);

    if (!Directory.Exists(repoPath))
    {
        return Results.BadRequest(new { error = $"La carpeta del proyecto no existe: {repoPath}" });
    }

    // Validate mode
    var mode = string.IsNullOrWhiteSpace(request.Mode) ? "medida" : request.Mode.Trim().ToLowerInvariant();
    if (mode != "medida" && mode != "base")
    {
        return Results.BadRequest(new { error = "Modo inválido" });
    }

    var ticket = tickets.Create(request.Ticket.Trim(), request.Title.Trim(), request.Offline, repoPath, request.AllowWrites, request.Description, mode);
    _ = Task.Run(() => pipeline.RunAsync(ticket, lifetime.ApplicationStopping));

    return Results.Ok(new { id = ticket.Id });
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
    }
}
