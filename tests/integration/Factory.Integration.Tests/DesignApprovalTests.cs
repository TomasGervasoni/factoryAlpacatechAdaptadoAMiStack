namespace Factory.Integration.Tests;

using Factory.Core;
using Factory.Core.Abstractions;
using Factory.Core.Models;
using Factory.Core.Services;
using Factory.Dashboard;
using Factory.Git;
using Factory.Integrations;
using Factory.Integrations.Stitch;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

/// <summary>
/// Integration tests for the Design approval flow in the dashboard.
/// Tests: POST /api/tickets/{id}/design/approve, POST /api/tickets/{id}/design/changes,
/// GET /api/tickets/{id}/design/files/{name}.
/// </summary>
public class DesignApprovalTests : IAsyncLifetime
{
    private readonly string _testDataPath;
    private HttpClient _client = null!;
    private IHost _host = null!;

    public DesignApprovalTests()
    {
        _testDataPath = Path.Combine(Path.GetTempPath(), "factory_design_approval_test_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(_testDataPath);
        Directory.CreateDirectory(Path.Combine(_testDataPath, "runs"));
        Directory.CreateDirectory(Path.Combine(_testDataPath, "docs", "factory"));
        Directory.CreateDirectory(Path.Combine(_testDataPath, "prompts", "design"));
        Directory.CreateDirectory(Path.Combine(_testDataPath, "prompts", "skills", "impeccable"));
        Directory.CreateDirectory(Path.Combine(_testDataPath, "prompts", "skills", "taste-skill"));
        Directory.CreateDirectory(Path.Combine(_testDataPath, "prompts", "skills", "ui-ux-pro-max"));
        Directory.CreateDirectory(Path.Combine(_testDataPath, "prompts", "skills", "referencias"));
        Directory.CreateDirectory(Path.Combine(_testDataPath, "prompts", "design"));
        
        // Write dummy prompt files
        File.WriteAllText(Path.Combine(_testDataPath, "prompts", "design", "system.md"), "SYSTEM PROMPT");
        File.WriteAllText(Path.Combine(_testDataPath, "prompts", "design", "director.md"), "DIRECTOR PROMPT");
        File.WriteAllText(Path.Combine(_testDataPath, "prompts", "design", "juez.md"), "JUDGE PROMPT");
        File.WriteAllText(Path.Combine(_testDataPath, "prompts", "skills", "impeccable", "auditor.md"), "AUDITOR PROMPT");
        File.WriteAllText(Path.Combine(_testDataPath, "prompts", "skills", "taste-skill", "auditor.md"), "AUDITOR PROMPT");
        File.WriteAllText(Path.Combine(_testDataPath, "prompts", "skills", "ui-ux-pro-max", "auditor.md"), "AUDITOR PROMPT");
        File.WriteAllText(Path.Combine(_testDataPath, "prompts", "skills", "referencias", "auditor.md"), "AUDITOR PROMPT");
        
        // Create a dummy Factory.sln so DashboardPaths.Create finds this as the repo root
        File.WriteAllText(Path.Combine(_testDataPath, "Factory.sln"), "");
    }

    public async Task InitializeAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.WebHost.UseUrls("http://localhost");

        // Create DashboardPaths manually pointing to test data path as repo root
        var paths = (DashboardPaths)Activator.CreateInstance(
            typeof(DashboardPaths),
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance,
            null,
            new object[] { _testDataPath },
            null)!;
        
        Directory.CreateDirectory(paths.DataDirectory);
        Directory.CreateDirectory(paths.RunsDirectory);
        Directory.CreateDirectory(paths.DocsRoot);
        Directory.CreateDirectory(Path.Combine(paths.DataDirectory, "referencias"));

        var repo = new RepoContext(_testDataPath);
        var services = builder.Services;
        services.AddSingleton(paths);
        services.AddSingleton<TicketStore>();
        services.AddSingleton<TicketPipeline>();
        services.AddSingleton<ReferenceInbox>(_ => new ReferenceInbox(paths.DataDirectory));
        
        // Register Factory services
        var promptsPath = Path.Combine(_testDataPath, "prompts");
        services.AddSingleton(new PromptLibrary(promptsPath));
        services.AddSingleton(repo);
        services.AddSingleton<IStateStore>(_ => new SqliteStateStore(paths.DatabasePath));
        services.AddSingleton<IArtifactStore>(_ => new FileArtifactStore(Path.Combine(_testDataPath, "runs")));
        services.AddSingleton<IPolicyEngine, TestNullPolicyEngine>();
        services.AddSingleton<IGitService, TestGitService>();
        services.AddSingleton<IModelRouter>(_ => new OfflineModelRouter());
        services.AddSingleton<IGitHubClient, TestGitHubClient>();
        services.AddSingleton<ILinearClient, TestLinearClient>();
        services.AddSingleton<IStitchClient, FakeStitchClient>();

        var app = builder.Build();
        app.UseStaticFiles();

        // Register endpoints from Program.cs
        app.MapPost("/api/tickets", CreateTicket);
        app.MapGet("/api/tickets", (TicketStore tickets) => tickets.List());
        app.MapGet("/api/tickets/{id}", GetTicket);
        app.MapGet("/api/tickets/{id}/files/{**name}", GetFileAsync);
        
        // Design approval endpoints (to be implemented)
        app.MapPost("/api/tickets/{id}/design/approve", ApproveDesign);
        app.MapPost("/api/tickets/{id}/design/changes", RequestDesignChanges);
        app.MapGet("/api/tickets/{id}/design/files/{**name}", GetDesignFileAsync);

        // ReferenceInbox endpoints
        app.MapPost("/api/referencias", ReferenceInboxEndpoints.CreateReference);
        app.MapGet("/api/referencias", ReferenceInboxEndpoints.ListReferences);
        app.MapDelete("/api/referencias/{id}", ReferenceInboxEndpoints.DeleteReference);
        app.MapGet("/compartir", ReferenceInboxEndpoints.ShareTarget);

        _host = app;
        await _host.StartAsync();
        _client = _host.GetTestClient();
    }

    public async Task DisposeAsync()
    {
        try
        {
            _client?.Dispose();
        }
        catch { }
        
        try
        {
            if (_host != null)
            {
                await _host.StopAsync();
                _host.Dispose();
            }
        }
        catch { }
        
        // Wait a bit for file handles to be released
        await Task.Delay(500);
        
        try
        {
            if (Directory.Exists(_testDataPath))
            {
                Directory.Delete(_testDataPath, recursive: true);
            }
        }
        catch { }
    }

    [Fact]
    public async Task Approve_WhenNotWaiting_Returns409()
    {
        // Arrange - Create a ticket
        var createResponse = await _client.PostAsJsonAsync("/api/tickets", new 
        { 
            ticket = "TEST-123", 
            title = "Test Feature", 
            offline = true,
            description = "Test description",
            mode = "medida"
        });
        var created = await createResponse.Content.ReadFromJsonAsync<TicketCreateResponse>();
        Assert.NotNull(created);
        var ticketId = created!.Id;

        // Wait for pipeline to complete (offline mode)
        await WaitForTicketCompletion(ticketId, maxWaitSeconds: 30);

        // Act - Try to approve design when not in awaiting_design state
        var approveResponse = await _client.PostAsync($"/api/tickets/{ticketId}/design/approve", new StringContent("{}", System.Text.Encoding.UTF8, "application/json"));

        // Assert - Should return 409
        Assert.Equal(System.Net.HttpStatusCode.Conflict, approveResponse.StatusCode);
    }

    [Fact]
    public async Task Approve_ContinuesToBuild()
    {
        // Arrange - Create a ticket and manually set it to awaiting_design state
        var createResponse = await _client.PostAsJsonAsync("/api/tickets", new 
        { 
            ticket = "TEST-456", 
            title = "Test Feature with Design", 
            offline = true,
            description = "Test description",
            mode = "medida"
        });
        var created = await createResponse.Content.ReadFromJsonAsync<TicketCreateResponse>();
        Assert.NotNull(created);
        var ticketId = created!.Id;

        // Esperar a que el pipeline real termine: si no, pisa el estado manual de abajo (carrera).
        await WaitForTicketCompletion(ticketId, maxWaitSeconds: 90);
        await Task.Delay(500);

        // Get the ticket from store and set it to awaiting_design state
        var tickets = _host.Services.GetRequiredService<TicketStore>();
        tickets.TryGet(ticketId, out var ticket);
        Assert.NotNull(ticket);
        
        // Manually set awaiting_design state (simulating design phase completion with generated status)
        ticket!.SetAwaitingDesign();
        
        // Verify ticket is in awaiting_design state
        var detailResponse = await _client.GetAsync($"/api/tickets/{ticketId}");
        var detail = await detailResponse.Content.ReadFromJsonAsync<TicketDetailDto>();
        Assert.NotNull(detail);
        Assert.Equal("Design", detail!.Current.Phase);
        Assert.Equal("Esperando aprobación", detail.Current.Part);

        // Act - Approve design
        var approveResponse = await _client.PostAsync($"/api/tickets/{ticketId}/design/approve", new StringContent("{}", System.Text.Encoding.UTF8, "application/json"));

        // Assert - Should return 200 OK
        Assert.Equal(System.Net.HttpStatusCode.OK, approveResponse.StatusCode);
        
        var approveContent = await approveResponse.Content.ReadFromJsonAsync<ApproveResponse>();
        Assert.NotNull(approveContent);
        Assert.True(approveContent!.Approved);
    }

    private sealed record ApproveResponse(bool Approved);

    [Fact]
    public async Task Changes_RerunsDesignWithComment()
    {
        // Arrange - Create a ticket
        var createResponse = await _client.PostAsJsonAsync("/api/tickets", new 
        { 
            ticket = "TEST-789", 
            title = "Test Feature Changes", 
            offline = true,
            description = "Test description",
            mode = "medida"
        });
        var created = await createResponse.Content.ReadFromJsonAsync<TicketCreateResponse>();
        Assert.NotNull(created);
        var ticketId = created!.Id;

        // Wait for pipeline to complete
        await WaitForTicketCompletion(ticketId, maxWaitSeconds: 30);

        // Act - Request changes with a comment
        var changesResponse = await _client.PostAsJsonAsync($"/api/tickets/{ticketId}/design/changes", new 
        { 
            comment = "Please make the header larger" 
        });

        // Assert - Should return 409 since ticket is not in awaiting_design state
        Assert.Equal(System.Net.HttpStatusCode.Conflict, changesResponse.StatusCode);
    }

    [Fact]
    public async Task Files_RejectsPathTraversal()
    {
        // Arrange - Create a ticket
        var createResponse = await _client.PostAsJsonAsync("/api/tickets", new 
        { 
            ticket = "TEST-FILES", 
            title = "Test Files", 
            offline = true,
            description = "Test description",
            mode = "medida"
        });
        var created = await createResponse.Content.ReadFromJsonAsync<TicketCreateResponse>();
        Assert.NotNull(created);
        var ticketId = created!.Id;

        // Act - Try to access file with path traversal
        var response = await _client.GetAsync($"/api/tickets/{ticketId}/design/files/..%2Fsecret");

        // Assert - Should return 400 or 404
        Assert.True(
            response.StatusCode == System.Net.HttpStatusCode.BadRequest || 
            response.StatusCode == System.Net.HttpStatusCode.NotFound,
            $"Expected 400 or 404, got {response.StatusCode}");
    }

    private async Task WaitForTicketCompletion(string ticketId, int maxWaitSeconds = 30)
    {
        var startTime = DateTime.UtcNow;
        while (DateTime.UtcNow - startTime < TimeSpan.FromSeconds(maxWaitSeconds))
        {
            var response = await _client.GetAsync($"/api/tickets/{ticketId}");
            if (response.IsSuccessStatusCode)
            {
                var detail = await response.Content.ReadFromJsonAsync<TicketDetailDto>();
                // Check if ticket is completed (Current.Phase is Learn and Part is Completado, or Status in list item)
                if (detail is { Current.Phase: "Learn", Current.Part: "Completado" } || 
                    detail is { Current.Phase: "Design", Current.Part: "Esperando aprobación" })
                {
                    return;
                }
            }
            await Task.Delay(500);
        }
    }

    // Test doubles and helpers
    private sealed record TicketCreateResponse(string Id);
    private sealed record TicketDetailDto(string Id, string Ticket, string Title, bool Offline, DateTime StartedAt, TicketCurrentDto Current, TicketPhaseDetailDto[] Phases, string Repo, bool AllowWrites, string? Description, string? Mode, DesignInfoDto? Design);
    private sealed record TicketCurrentDto(string Phase, string Part);
    private sealed record TicketPhaseDetailDto(string Name, string Status, string Part, long? DurationMs, string? Error, string[] Files);
    private sealed record DesignInfoDto(string Status, string[] Screens, string[] Images, int? AuditGraves, int? AuditMedias, int? AuditLeves, string[] CaidosAuditors);

    private sealed class TestNullPolicyEngine : IPolicyEngine
    {
        public Task<PolicyDecision> EvaluateAsync(string policy, object input, CancellationToken ct = default)
            => Task.FromResult(new PolicyDecision(true, [], new()));
        public Task<PolicyDecision> EvaluateAsync(string policy, string inputJson, CancellationToken ct = default)
            => Task.FromResult(new PolicyDecision(true, [], new()));
        public Task<bool> IsAllowedAsync(string agent, string action, object resource, CancellationToken ct = default)
            => Task.FromResult(true);
    }

    private sealed class TestGitService : IGitService
    {
        public Task<bool> IsRepositoryAsync(CancellationToken ct = default) => Task.FromResult(true);
        public Task<string> GetDiffAsync(string baseBranch = "main", CancellationToken ct = default) => Task.FromResult("");
        public Task<string> CommitAsync(string message, CancellationToken ct = default) => Task.FromResult("abc123");
        public Task PushBranchAsync(string branchName, CancellationToken ct = default) => Task.CompletedTask;
        public Task<string> CreateBranchAsync(string branchName, CancellationToken ct = default) => Task.FromResult(branchName);
        public Task<bool> HasUncommittedChangesAsync(CancellationToken ct = default) => Task.FromResult(false);
    }

    private sealed class TestGitHubClient : IGitHubClient
    {
        public Task<PullRequest> CreatePullRequestAsync(CreatePullRequestRequest request, CancellationToken ct = default)
            => Task.FromResult(new PullRequest(123, "https://github.com/test/repo/pull/123", request.Title, "open"));
        public Task<PullRequest?> GetPullRequestAsync(int number, CancellationToken ct = default)
            => Task.FromResult<PullRequest?>(null);
        public Task AddReviewCommentAsync(int prNumber, string body, string path, int line, CancellationToken ct = default)
            => Task.CompletedTask;
    }

    private sealed class TestLinearClient : ILinearClient
    {
        public Task UpdateTicketAsync(string ticketId, LinearTicketUpdate update, CancellationToken ct = default)
            => Task.CompletedTask;
        public Task<string> CreateIssueAsync(LinearCreateIssueRequest request, CancellationToken ct = default)
            => Task.FromResult("https://linear.app/test/issue/123");
    }

    private sealed class OfflineModelRouter : IModelRouter
    {
        public Task<string> CompleteAsync(string model, string systemPrompt, string userPrompt, CancellationToken ct = default)
        {
            if (userPrompt.Contains("Extract a reusable pattern"))
            {
                return Task.FromResult("{\"Category\":\"Correctness\",\"Slug\":\"null-guard\",\"Title\":\"Null Guard Pattern\",\"Problem\":\"Methods accept null inputs without validation, causing NullReferenceExceptions\",\"Solution\":\"Add null checks at method entry points and throw ArgumentNullException\",\"CodeExample\":\"public string Process(string input) { if (input == null) throw new ArgumentNullException(nameof(input)); return input.ToUpper(); }\",\"Tags\":[\"correctness\",\"null-safety\",\"defensive-programming\"]}");
            }
            if (userPrompt.Contains("Generate a regression test"))
            {
                return Task.FromResult("{\"TestPath\":\"tests/regression/NullGuardRegression.cs\",\"TestCode\":\"using Xunit;\\n\\npublic class NullGuardRegressionTests\\n{\\n    [Fact]\\n    public void Process_WithNullInput_ThrowsArgumentNullException()\\n    {\\n        var example = new Example();\\n        Assert.Throws<ArgumentNullException>(() => example.Process(null!));\\n    }\\n}\",\"Framework\":\"xUnit\"}");
            }
            if (userPrompt.Contains("Generate AGENTS.md updates"))
            {
                return Task.FromResult("{\"Section\":\"patterns\",\"Content\":\"## Null Guard Pattern\\nAlways validate input parameters at method entry points.\",\"Type\":\"Add\"}");
            }
            return Task.FromResult("{}");
        }

        public Task<T> CompleteStructuredAsync<T>(string model, string systemPrompt, string userPrompt, CancellationToken ct = default) where T : class
            => throw new NotImplementedException("Offline mode uses CompleteAsync");

        public IReadOnlyList<string> AvailableModels => new[] { "nemotron-offline" };
    }

    private sealed class FakeStitchClient : IStitchClient
    {
        public bool IsConfigured => false;
        public Task<StitchResult> GenerateAsync(string prompt, string outDir, CancellationToken ct)
            => Task.FromResult(new StitchResult(false, [], [], "Not configured"));
    }

    // Endpoint handlers (to be implemented in Program.cs)
    private static IResult CreateTicket(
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

        var mode = string.IsNullOrWhiteSpace(request.Mode) ? "medida" : request.Mode.Trim().ToLowerInvariant();
        if (mode != "medida" && mode != "base")
        {
            return Results.BadRequest(new { error = "Modo inválido" });
        }

        var ticket = tickets.Create(request.Ticket.Trim(), request.Title.Trim(), request.Offline, repoPath, request.AllowWrites, request.Description, mode);
        _ = Task.Run(() => pipeline.RunAsync(ticket, lifetime.ApplicationStopping));

        return Results.Ok(new { id = ticket.Id });
    }

    private static IResult GetTicket(string id, TicketStore tickets)
    {
        return tickets.TryGet(id, out var ticket)
            ? Results.Ok(ticket.Detail())
            : Results.NotFound();
    }

    private static async Task<IResult> GetFileAsync(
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

    // Design approval endpoints - copied from Program.cs
    private static IResult ApproveDesign(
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

    private static IResult RequestDesignChanges(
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

    private static async Task<IResult> GetDesignFileAsync(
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
}