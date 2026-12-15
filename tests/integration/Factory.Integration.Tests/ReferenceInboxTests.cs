namespace Factory.Integration.Tests;

using Factory.Core;
using Factory.Dashboard;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

/// <summary>
/// Integration tests for the ReferenceInbox (bandeja de Reels) feature.
/// Tests cover: POST /api/referencias, GET /api/referencias, DELETE /api/referencias/{id},
/// and GET /compartir?url=...&amp;text=...&amp;title=... (Web Share Target).
/// </summary>
public class ReferenceInboxTests : IAsyncLifetime
{
    private readonly string _testDataPath;
    private HttpClient _client = null!;
    private IHost _host = null!;

    public ReferenceInboxTests()
    {
        _testDataPath = Path.Combine(Path.GetTempPath(), "factory_ref_inbox_test_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(_testDataPath);
        Directory.CreateDirectory(Path.Combine(_testDataPath, "runs"));
        Directory.CreateDirectory(Path.Combine(_testDataPath, "docs", "factory"));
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

        var app = builder.Build();
        app.UseStaticFiles();

        // Register ReferenceInbox endpoints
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
        _client?.Dispose();
        if (_host != null)
        {
            await _host.StopAsync();
            _host.Dispose();
        }
        if (Directory.Exists(_testDataPath))
        {
            Directory.Delete(_testDataPath, recursive: true);
        }
    }

    [Fact]
    public async Task Post_SavesAndLists()
    {
        // Act
        var response = await _client.PostAsJsonAsync("/api/referencias", new { url = "https://www.instagram.com/reel/abc123/", nota = "Para revisar luego" });
        var created = await response.Content.ReadFromJsonAsync<ReferenceItemDto>();

        // Assert
        Assert.Equal(System.Net.HttpStatusCode.Created, response.StatusCode);
        Assert.NotNull(created);
        Assert.Equal("https://www.instagram.com/reel/abc123/", created!.Url);
        Assert.Equal("Para revisar luego", created.Nota);
        Assert.Equal("pendiente", created.Estado);

        // GET should return the item
        var listResponse = await _client.GetFromJsonAsync<ReferenceItemDto[]>("/api/referencias");
        Assert.NotNull(listResponse);
        Assert.Single(listResponse!);
        Assert.Equal("https://www.instagram.com/reel/abc123/", listResponse![0].Url);
    }

    [Fact]
    public async Task Post_TextWithLink_ExtractsUrl()
    {
        // Act - Send text containing a URL
        var response = await _client.PostAsJsonAsync("/api/referencias", new { url = "Mirá esto https://www.instagram.com/reel/abc/?igsh=x", nota = "" });
        var created = await response.Content.ReadFromJsonAsync<ReferenceItemDto>();

        // Assert
        Assert.Equal(System.Net.HttpStatusCode.Created, response.StatusCode);
        Assert.NotNull(created);
        Assert.StartsWith("https://www.instagram.com/reel/abc", created!.Url);
    }

    [Fact]
    public async Task Post_Duplicate_Returns200Existing()
    {
        // Arrange - Create first
        await _client.PostAsJsonAsync("/api/referencias", new { url = "https://www.instagram.com/reel/dup/", nota = "primera" });

        // Act - Create duplicate
        var response = await _client.PostAsJsonAsync("/api/referencias", new { url = "https://www.instagram.com/reel/dup/", nota = "segunda" });
        var created = await response.Content.ReadFromJsonAsync<ReferenceItemDto>();

        // Assert - Should return 200 with existing item (not 201)
        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
        Assert.NotNull(created);
        Assert.Equal("https://www.instagram.com/reel/dup/", created!.Url);
        Assert.Equal("primera", created.Nota); // Original nota preserved

        // List should have only one
        var list = await _client.GetFromJsonAsync<ReferenceItemDto[]>("/api/referencias");
        Assert.Single(list!);
    }

    [Fact]
    public async Task Post_NotAUrl_Returns400()
    {
        // Act
        var response = await _client.PostAsJsonAsync("/api/referencias", new { url = "no es una url", nota = "" });

        // Assert
        Assert.Equal(System.Net.HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Share_GetSavesAndShowsOk()
    {
        // Act - Simulate Web Share Target GET
        var response = await _client.GetAsync("/compartir?url=https%3A%2F%2Fwww.instagram.com%2Freel%2Fshare123%2F&text=Mira%20esto&title=Reel%20compartido");
        var html = await response.Content.ReadAsStringAsync();

        // Assert
        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Guardado", html);
        Assert.Contains("Ver bandeja", html);

        // Verify it was saved
        var list = await _client.GetFromJsonAsync<ReferenceItemDto[]>("/api/referencias");
        Assert.NotNull(list);
        Assert.Single(list!);
        Assert.Equal("https://www.instagram.com/reel/share123/", list![0].Url);
    }

    [Fact]
    public async Task Delete_RemovesItem()
    {
        // Arrange - Create item
        var createResponse = await _client.PostAsJsonAsync("/api/referencias", new { url = "https://www.instagram.com/reel/todelete/", nota = "para borrar" });
        var created = await createResponse.Content.ReadFromJsonAsync<ReferenceItemDto>();
        Assert.NotNull(created);

        // Act - Delete
        var deleteResponse = await _client.DeleteAsync($"/api/referencias/{created!.Id}");

        // Assert
        Assert.Equal(System.Net.HttpStatusCode.NoContent, deleteResponse.StatusCode);

        // Verify removed
        var list = await _client.GetFromJsonAsync<ReferenceItemDto[]>("/api/referencias");
        Assert.Empty(list!);
    }

    [Fact]
    public async Task List_NewestFirst()
    {
        // Arrange - Create multiple with small delays
        await _client.PostAsJsonAsync("/api/referencias", new { url = "https://www.instagram.com/reel/first/", nota = "1" });
        await Task.Delay(10);
        await _client.PostAsJsonAsync("/api/referencias", new { url = "https://www.instagram.com/reel/second/", nota = "2" });
        await Task.Delay(10);
        await _client.PostAsJsonAsync("/api/referencias", new { url = "https://www.instagram.com/reel/third/", nota = "3" });

        // Act
        var list = await _client.GetFromJsonAsync<ReferenceItemDto[]>("/api/referencias");

        // Assert - Newest first
        Assert.NotNull(list);
        Assert.Equal(3, list!.Length);
        Assert.Equal("https://www.instagram.com/reel/third/", list[0].Url);
        Assert.Equal("https://www.instagram.com/reel/second/", list[1].Url);
        Assert.Equal("https://www.instagram.com/reel/first/", list[2].Url);
    }

    private sealed record ReferenceItemDto(string Id, string Url, string? Nota, DateTime GuardadoEn, string Estado);
}
