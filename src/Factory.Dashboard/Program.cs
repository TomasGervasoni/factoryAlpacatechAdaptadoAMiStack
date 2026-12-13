using Factory.Core.Abstractions;
using Factory.Core.Services;
using Factory.Dashboard;
using Factory.Git;
using Factory.Integrations;
using Microsoft.Extensions.Hosting;

const string dashboardUrl = "http://127.0.0.1:5080";

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.UseUrls(dashboardUrl);

var paths = DashboardPaths.Create(builder.Environment.ContentRootPath);
Directory.CreateDirectory(paths.DataDirectory);
Directory.CreateDirectory(paths.RunsDirectory);
Directory.CreateDirectory(paths.DocsRoot);

builder.Services.AddSingleton(paths);
builder.Services.AddSingleton<TicketStore>();
builder.Services.AddSingleton<ArtifactPublisher>();
builder.Services.AddSingleton<TicketPipeline>();
builder.Services.AddSingleton<IStateStore>(_ => new SqliteStateStore(paths.DatabasePath));
builder.Services.AddSingleton<IArtifactStore>(_ => new FileArtifactStore(paths.RunsDirectory));
builder.Services.AddSingleton<IPolicyEngine, AllowAllPolicyEngine>();
builder.Services.AddSingleton<IGitService>(_ => new GitService(paths.RepositoryRoot));
builder.Services.AddSingleton<IModelRouter>(_ => new ModelRouter(builder.Configuration));
builder.Services.AddHttpClient<IGitHubClient, GitHubClient>();
builder.Services.AddHttpClient<ILinearClient, LinearClient>();

var app = builder.Build();
ServiceProviderHolder.Provider = app.Services;

app.UseDefaultFiles();
app.UseStaticFiles();

app.MapPost("/api/tickets", CreateTicket);
app.MapGet("/api/tickets", (TicketStore tickets) => tickets.List());
app.MapGet("/api/tickets/{id}", GetTicket);
app.MapGet("/api/tickets/{id}/files/{**name}", GetFileAsync);

app.Run();

static IResult CreateTicket(
    CreateTicketRequest? request,
    TicketStore tickets,
    TicketPipeline pipeline,
    IHostApplicationLifetime lifetime)
{
    if (request is null || string.IsNullOrWhiteSpace(request.Ticket) || string.IsNullOrWhiteSpace(request.Title))
    {
        return Results.BadRequest(new { error = "ticket and title are required" });
    }

    var ticket = tickets.Create(request.Ticket.Trim(), request.Title.Trim(), request.Offline);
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
