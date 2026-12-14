namespace Factory.Core.Tests;

using Factory.Agents;
using Factory.Core.Abstractions;
using Factory.Core.Models;
using Factory.Core.Services;
using Factory.Orchestration.PhaseRunners;
using Microsoft.Extensions.Logging;
using System.Collections.Concurrent;
using System.IO;
using Xunit;

public sealed class SpecPromptTests
{
    private sealed class FakeAgent : IAgent
    {
        public string Name => "fake";
        public string Model => "fake";

        public string? LastPrompt { get; private set; }
        public Dictionary<string, object>? LastContext { get; private set; }

        public Task<string> ExecuteAsync(string prompt, Dictionary<string, object> context, CancellationToken ct = default)
        {
            LastPrompt = prompt;
            LastContext = context;
            return Task.FromResult("{}");
        }

        public Task<T> ExecuteStructuredAsync<T>(string prompt, Dictionary<string, object> context, CancellationToken ct = default) where T : class
        {
            LastPrompt = prompt;
            LastContext = context;

            // Return minimal valid SpecAgentOutput JSON
            var json = """
            {
              "SpecMarkdown": "# Test Spec\n\n## Overview\nTest spec.",
              "Criteria": {
                "FeatureId": "test-feature",
                "Criteria": [
                  { "Id": "AC-01", "Description": "Test", "Script": "echo pass", "Type": "Unit", "TimeoutSeconds": 10 }
                ]
              },
              "Context": {
                "Data": { "feature_id": "test-feature", "source": "fake" }
              }
            }
            """;
            var result = System.Text.Json.JsonSerializer.Deserialize<T>(json, new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            return Task.FromResult(result ?? throw new InvalidOperationException("Failed to deserialize"));
        }
    }

    private sealed class FakeArtifactStore : IArtifactStore
    {
        public Task<string> SaveAsync(string runId, string phase, string name, string content, CancellationToken ct = default)
        {
            return Task.FromResult($"/fake/{runId}/{phase}/{name}");
        }

        public Task<string?> LoadAsync(string runId, string phase, string name, CancellationToken ct = default)
        {
            return Task.FromResult<string?>(null);
        }

        public Task<IReadOnlyList<string>> ListAsync(string runId, string phase, CancellationToken ct = default)
        {
            return Task.FromResult<IReadOnlyList<string>>(Array.Empty<string>());
        }
    }

    [Fact]
    public async Task Prompt_IncludesTitleAndDescription()
    {
        // Arrange
        using var tempDir = new TempDirectory();
        var promptsDir = Path.Combine(tempDir.DirPath, "prompts", "spec");
        Directory.CreateDirectory(promptsDir);
        File.WriteAllText(Path.Combine(promptsDir, "system.md"), "SYSTEM PROMPT");

        var prompts = new PromptLibrary(Path.Combine(tempDir.DirPath, "prompts"));
        var artifactStore = new FakeArtifactStore();
        var loggerFactory = LoggerFactory.Create(_ => { });
        var fakeAgent = new FakeAgent();

        var run = new Run(
            Id: "run-1",
            FeatureId: "test-feature",
            CurrentPhase: RunPhase.Spec,
            Status: RunStatus.Running,
            StartedAt: DateTime.UtcNow,
            CompletedAt: null,
            SpecPath: null,
            PlanPath: null,
            ReviewPath: null,
            VerifyPath: null,
            ShipPath: null,
            LearnPath: null,
            Metadata: new Dictionary<string, object>
            {
                ["title"] = "Tienda online de ropa",
                ["description"] = "pago con MercadoPago",
                ["mode"] = "medida"
            },
            RepoPath: null
        );

        var runner = new SpecPhaseRunner(fakeAgent, artifactStore, loggerFactory.CreateLogger<SpecPhaseRunner>(), prompts);

        // Act
        await runner.ExecuteAsync(run, CancellationToken.None);

        // Assert
        Assert.NotNull(fakeAgent.LastPrompt);
        Assert.Contains("Ticket: test-feature", fakeAgent.LastPrompt);
        Assert.Contains("Título: Tienda online de ropa", fakeAgent.LastPrompt);
        Assert.Contains("Modo: medida", fakeAgent.LastPrompt);
        Assert.Contains("Pedido del cliente:", fakeAgent.LastPrompt);
        Assert.Contains("pago con MercadoPago", fakeAgent.LastPrompt);
    }

    [Fact]
    public async Task Prompt_EmptyDescription_UsesTitleOnly()
    {
        // Arrange
        using var tempDir = new TempDirectory();
        var promptsDir = Path.Combine(tempDir.DirPath, "prompts", "spec");
        Directory.CreateDirectory(promptsDir);
        File.WriteAllText(Path.Combine(promptsDir, "system.md"), "SYSTEM PROMPT");

        var prompts = new PromptLibrary(Path.Combine(tempDir.DirPath, "prompts"));
        var artifactStore = new FakeArtifactStore();
        var loggerFactory = LoggerFactory.Create(_ => { });
        var fakeAgent = new FakeAgent();

        var run = new Run(
            Id: "run-2",
            FeatureId: "test-feature-2",
            CurrentPhase: RunPhase.Spec,
            Status: RunStatus.Running,
            StartedAt: DateTime.UtcNow,
            CompletedAt: null,
            SpecPath: null,
            PlanPath: null,
            ReviewPath: null,
            VerifyPath: null,
            ShipPath: null,
            LearnPath: null,
            Metadata: new Dictionary<string, object>
            {
                ["title"] = "Tienda online de ropa",
                ["description"] = "",
                ["mode"] = "medida"
            },
            RepoPath: null
        );

        var runner = new SpecPhaseRunner(fakeAgent, artifactStore, loggerFactory.CreateLogger<SpecPhaseRunner>(), prompts);

        // Act
        await runner.ExecuteAsync(run, CancellationToken.None);

        // Assert
        Assert.NotNull(fakeAgent.LastPrompt);
        Assert.Contains("Ticket: test-feature-2", fakeAgent.LastPrompt);
        Assert.Contains("Título: Tienda online de ropa", fakeAgent.LastPrompt);
        Assert.Contains("Modo: medida", fakeAgent.LastPrompt);
        Assert.DoesNotContain("Pedido del cliente:", fakeAgent.LastPrompt);
    }

    [Fact]
    public async Task Context_HasSpecSystemPrompt()
    {
        // Arrange
        using var tempDir = new TempDirectory();
        var promptsDir = Path.Combine(tempDir.DirPath, "prompts", "spec");
        Directory.CreateDirectory(promptsDir);
        File.WriteAllText(Path.Combine(promptsDir, "system.md"), "SOY EL SPEC");

        var prompts = new PromptLibrary(Path.Combine(tempDir.DirPath, "prompts"));
        var artifactStore = new FakeArtifactStore();
        var loggerFactory = LoggerFactory.Create(_ => { });
        var fakeAgent = new FakeAgent();

        var run = new Run(
            Id: "run-3",
            FeatureId: "test-feature-3",
            CurrentPhase: RunPhase.Spec,
            Status: RunStatus.Running,
            StartedAt: DateTime.UtcNow,
            CompletedAt: null,
            SpecPath: null,
            PlanPath: null,
            ReviewPath: null,
            VerifyPath: null,
            ShipPath: null,
            LearnPath: null,
            Metadata: new Dictionary<string, object>
            {
                ["title"] = "Test Title",
                ["description"] = "Test description",
                ["mode"] = "medida"
            },
            RepoPath: null
        );

        var runner = new SpecPhaseRunner(fakeAgent, artifactStore, loggerFactory.CreateLogger<SpecPhaseRunner>(), prompts);

        // Act
        await runner.ExecuteAsync(run, CancellationToken.None);

        // Assert
        Assert.NotNull(fakeAgent.LastContext);
        Assert.True(fakeAgent.LastContext.ContainsKey("system_prompt"));
        Assert.Equal("SOY EL SPEC", fakeAgent.LastContext["system_prompt"]);
    }

    private sealed class TempDirectory : IDisposable
    {
        public string DirPath { get; }
        public TempDirectory()
        {
            DirPath = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
            Directory.CreateDirectory(DirPath);
        }
        public void Dispose()
        {
            try { Directory.Delete(DirPath, true); } catch { }
        }
    }
}
