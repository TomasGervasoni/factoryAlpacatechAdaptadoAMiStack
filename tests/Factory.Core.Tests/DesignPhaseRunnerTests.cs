namespace Factory.Core.Tests;

using Factory.Agents;
using Factory.Core.Abstractions;
using Factory.Core.Models;
using Factory.Core.Services;
using Factory.Integrations.Stitch;
using Factory.Orchestration.PhaseRunners;
using Factory.Review.Audit;
using Microsoft.Extensions.Logging;
using System.Collections.Concurrent;
using System.IO;
using System.Text.Json;
using Xunit;

public sealed class DesignPhaseRunnerTests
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

            var typeName = typeof(T).Name;
            string json;
            
            if (typeName == "DirectorOutput")
            {
                json = """
                {
                  "BriefMarkdown": "# Design Brief\n\n## Overview\nTest brief."
                }
                """;
            }
            else if (typeName == "StitchPromptOutput")
            {
                json = """
                {
                  "StitchPrompt": "Design a modern e-commerce homepage with product grid and cart."
                }
                """;
            }
            else
            {
                json = """
                {
                  "BriefMarkdown": "# Design Brief\n\n## Overview\nTest brief.",
                  "StitchPrompt": "Design a modern e-commerce homepage with product grid and cart."
                }
                """;
            }
            
            var result = System.Text.Json.JsonSerializer.Deserialize<T>(json, new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            return Task.FromResult(result ?? throw new InvalidOperationException("Failed to deserialize"));
        }
    }

    private sealed class FakeStitchClient : IStitchClient
    {
        public bool IsConfigured { get; set; } = true;
        public int CallCount { get; private set; }
        public string? LastPrompt { get; private set; }
        public string? LastOutDir { get; private set; }
        public StitchResult ResultToReturn { get; set; } = new StitchResult(true, ["screen1.html", "screen2.html"], ["image1.png"], null);

        public Task<StitchResult> GenerateAsync(string prompt, string outDir, CancellationToken ct)
        {
            CallCount++;
            LastPrompt = prompt;
            LastOutDir = outDir;
            return Task.FromResult(ResultToReturn);
        }
    }

    private sealed class FakeAuditPanel
    {
        public int CallCount { get; private set; }
        public AuditReport ReportToReturn { get; set; } = new AuditReport([], [], 0, 0, 0);
        public List<(IReadOnlyList<AuditorSpec> auditors, string material)> Calls { get; } = new();

        public Task<AuditReport> RunAsync(IReadOnlyList<AuditorSpec> auditors, string material, CancellationToken ct = default)
        {
            CallCount++;
            Calls.Add((auditors, material));
            return Task.FromResult(ReportToReturn);
        }
    }

    private sealed class FakeArtifactStore : IArtifactStore
    {
        public Dictionary<string, string> SavedContent { get; } = new();
        public Dictionary<string, string> LoadedContent { get; } = new();

        public Task<string> SaveAsync(string runId, string phase, string name, string content, CancellationToken ct = default)
        {
            var key = $"{runId}/{phase}/{name}";
            SavedContent[key] = content;
            return Task.FromResult($"/fake/{key}");
        }

        public Task<string?> LoadAsync(string runId, string phase, string name, CancellationToken ct = default)
        {
            var key = $"{runId}/{phase}/{name}";
            if (LoadedContent.TryGetValue(key, out var content))
            {
                return Task.FromResult<string?>(content);
            }
            return Task.FromResult<string?>(null);
        }

        public Task<IReadOnlyList<string>> ListAsync(string runId, string phase, CancellationToken ct = default)
        {
            return Task.FromResult<IReadOnlyList<string>>(Array.Empty<string>());
        }
    }

    private sealed class TempDirectory : IDisposable
    {
        public string DirPath { get; }
        public TempDirectory()
        {
            DirPath = Path.Combine(Path.GetTempPath(), $"design_test_{Guid.NewGuid()}");
            Directory.CreateDirectory(DirPath);
        }
        public void Dispose()
        {
            try { Directory.Delete(DirPath, true); } catch { }
        }
    }

    [Fact]
    public async Task Offline_Skips()
    {
        // Arrange
        using var tempDir = new TempDirectory();
        var promptsDir = Path.Combine(tempDir.DirPath, "prompts", "design");
        Directory.CreateDirectory(promptsDir);
        File.WriteAllText(Path.Combine(promptsDir, "system.md"), "SYSTEM PROMPT");
        File.WriteAllText(Path.Combine(promptsDir, "director.md"), "DIRECTOR PROMPT");

        var prompts = new PromptLibrary(Path.Combine(tempDir.DirPath, "prompts"));
        var artifactStore = new FakeArtifactStore();
        var loggerFactory = LoggerFactory.Create(_ => { });
        var fakeAgent = new FakeAgent();
        var fakeStitch = new FakeStitchClient();
        var fakeAudit = new FakeAuditPanel();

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
                ["title"] = "Test Feature",
                ["description"] = "Test description",
                ["mode"] = "medida"
            },
            RepoPath: tempDir.DirPath
        );

        // Create a runner with offline=true
        var runner = new DesignPhaseRunner(
            fakeAgent,
            artifactStore,
            loggerFactory.CreateLogger<DesignPhaseRunner>(),
            prompts,
            fakeStitch,
            (auditors, material, ct) => fakeAudit.RunAsync(auditors, material, ct),
            offline: true,
            repoContext: new RepoContext(tempDir.DirPath, ReadOnly: false));

        // Act
        var result = await runner.ExecuteAsync(run, CancellationToken.None);

        // Assert
        Assert.True(result.Success);
        Assert.Equal("skipped", GetManifestStatus(artifactStore, run.Id));
        Assert.Equal(0, fakeStitch.CallCount);
        Assert.Equal(0, fakeAudit.CallCount);
    }

    [Fact]
    public async Task ModeBase_Skips()
    {
        // Arrange
        using var tempDir = new TempDirectory();
        var promptsDir = Path.Combine(tempDir.DirPath, "prompts", "design");
        Directory.CreateDirectory(promptsDir);
        File.WriteAllText(Path.Combine(promptsDir, "system.md"), "SYSTEM PROMPT");
        File.WriteAllText(Path.Combine(promptsDir, "director.md"), "DIRECTOR PROMPT");

        var prompts = new PromptLibrary(Path.Combine(tempDir.DirPath, "prompts"));
        var artifactStore = new FakeArtifactStore();
        var loggerFactory = LoggerFactory.Create(_ => { });
        var fakeAgent = new FakeAgent();
        var fakeStitch = new FakeStitchClient();
        var fakeAudit = new FakeAuditPanel();

        var run = new Run(
            Id: "run-2",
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
                ["title"] = "Test Feature",
                ["description"] = "Test description",
                ["mode"] = "base"
            },
            RepoPath: tempDir.DirPath
        );

        var runner = new DesignPhaseRunner(
            fakeAgent,
            artifactStore,
            loggerFactory.CreateLogger<DesignPhaseRunner>(),
            prompts,
            fakeStitch,
            (auditors, material, ct) => fakeAudit.RunAsync(auditors, material, ct),
            offline: false,
            repoContext: new RepoContext(tempDir.DirPath, ReadOnly: false));

        // Act
        var result = await runner.ExecuteAsync(run, CancellationToken.None);

        // Assert
        Assert.True(result.Success);
        Assert.Equal("skipped", GetManifestStatus(artifactStore, run.Id));
        Assert.Equal(0, fakeStitch.CallCount);
        Assert.Equal(0, fakeAudit.CallCount);
    }

    [Fact]
    public async Task NoKey_ManualWithPrompt()
    {
        // Arrange
        using var tempDir = new TempDirectory();
        var promptsDir = Path.Combine(tempDir.DirPath, "prompts", "design");
        Directory.CreateDirectory(promptsDir);
        File.WriteAllText(Path.Combine(promptsDir, "system.md"), "SYSTEM PROMPT");
        File.WriteAllText(Path.Combine(promptsDir, "director.md"), "DIRECTOR PROMPT");

        var prompts = new PromptLibrary(Path.Combine(tempDir.DirPath, "prompts"));
        var artifactStore = new FakeArtifactStore();
        artifactStore.LoadedContent["run-3/spec/spec.md"] = "# Test Spec\n\nTest specification content.";
        artifactStore.LoadedContent["run-3/spec/criteria.json"] = "{}";
        artifactStore.LoadedContent["run-3/spec/context.json"] = "{}";
        var loggerFactory = LoggerFactory.Create(_ => { });
        var fakeAgent = new FakeAgent();
        var fakeStitch = new FakeStitchClient { IsConfigured = false };
        var fakeAudit = new FakeAuditPanel();

        var run = new Run(
            Id: "run-3",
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
                ["title"] = "Test Feature",
                ["description"] = "Test description",
                ["mode"] = "medida"
            },
            RepoPath: tempDir.DirPath
        );

        var runner = new DesignPhaseRunner(
            fakeAgent,
            artifactStore,
            loggerFactory.CreateLogger<DesignPhaseRunner>(),
            prompts,
            fakeStitch,
            (auditors, material, ct) => fakeAudit.RunAsync(auditors, material, ct),
            offline: false,
            repoContext: new RepoContext(tempDir.DirPath, ReadOnly: false));

        // Act
        var result = await runner.ExecuteAsync(run, CancellationToken.None);

        // Assert
        Assert.True(result.Success);
        Assert.Equal("manual", GetManifestStatus(artifactStore, run.Id));
        
        // Check stitch-prompt.md exists
        var key = $"{run.Id}/design/stitch-prompt.md";
        Assert.True(artifactStore.SavedContent.ContainsKey(key));
        Assert.Contains("Design a modern e-commerce homepage", artifactStore.SavedContent[key]);
        
        Assert.Equal(0, fakeStitch.CallCount);
        Assert.Equal(0, fakeAudit.CallCount);
    }

    [Fact]
    public async Task StitchError_ManualNotFailure()
    {
        // Arrange
        using var tempDir = new TempDirectory();
        var promptsDir = Path.Combine(tempDir.DirPath, "prompts", "design");
        Directory.CreateDirectory(promptsDir);
        File.WriteAllText(Path.Combine(promptsDir, "system.md"), "SYSTEM PROMPT");
        File.WriteAllText(Path.Combine(promptsDir, "director.md"), "DIRECTOR PROMPT");

        var prompts = new PromptLibrary(Path.Combine(tempDir.DirPath, "prompts"));
        var artifactStore = new FakeArtifactStore();
        artifactStore.LoadedContent["run-4/spec/spec.md"] = "# Test Spec\n\nTest specification content.";
        artifactStore.LoadedContent["run-4/spec/criteria.json"] = "{}";
        artifactStore.LoadedContent["run-4/spec/context.json"] = "{}";
        var loggerFactory = LoggerFactory.Create(_ => { });
        var fakeAgent = new FakeAgent();
        var fakeStitch = new FakeStitchClient 
        { 
            IsConfigured = true,
            ResultToReturn = new StitchResult(false, [], [], "Stitch CLI error: network timeout")
        };
        var fakeAudit = new FakeAuditPanel();

        var run = new Run(
            Id: "run-4",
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
                ["title"] = "Test Feature",
                ["description"] = "Test description",
                ["mode"] = "medida"
            },
            RepoPath: tempDir.DirPath
        );

        var runner = new DesignPhaseRunner(
            fakeAgent,
            artifactStore,
            loggerFactory.CreateLogger<DesignPhaseRunner>(),
            prompts,
            fakeStitch,
            (auditors, material, ct) => fakeAudit.RunAsync(auditors, material, ct),
            offline: false,
            repoContext: new RepoContext(tempDir.DirPath, ReadOnly: false));

        // Act
        var result = await runner.ExecuteAsync(run, CancellationToken.None);

        // Assert
        Assert.True(result.Success); // Phase succeeds even if Stitch fails
        Assert.Equal("manual", GetManifestStatus(artifactStore, run.Id));
        
        // Check error is in manifest
        var manifestKey = $"{run.Id}/design/manifest.json";
        Assert.True(artifactStore.SavedContent.ContainsKey(manifestKey));
        var manifest = JsonSerializer.Deserialize<DesignManifest>(artifactStore.SavedContent[manifestKey]);
        Assert.NotNull(manifest);
        Assert.Equal("manual", manifest.Status);
        Assert.Equal("Stitch CLI error: network timeout", manifest.Error);
        
        Assert.Equal(1, fakeStitch.CallCount);
        Assert.Equal(0, fakeAudit.CallCount);
    }

    [Fact]
    public async Task ReadOnly_WritesToRunsDir_NotRepo()
    {
        // Arrange
        using var tempDir = new TempDirectory();
        var repoDir = Path.Combine(tempDir.DirPath, "repo");
        var runsDir = Path.Combine(tempDir.DirPath, "runs");
        Directory.CreateDirectory(repoDir);
        Directory.CreateDirectory(runsDir);

        var promptsDir = Path.Combine(repoDir, "prompts", "design");
        Directory.CreateDirectory(promptsDir);
        File.WriteAllText(Path.Combine(promptsDir, "system.md"), "SYSTEM PROMPT");
        File.WriteAllText(Path.Combine(promptsDir, "director.md"), "DIRECTOR PROMPT");

        var prompts = new PromptLibrary(Path.Combine(repoDir, "prompts"));
        
        // Use a real FileArtifactStore pointing to runsDir (read-only mode)
        var artifactStore = new FileArtifactStore(runsDir);
        // Pre-save spec artifacts
        await artifactStore.SaveAsync("run-5", "spec", "spec.md", "# Test Spec\n\nTest specification content.", CancellationToken.None);
        await artifactStore.SaveAsync("run-5", "spec", "criteria.json", "{}", CancellationToken.None);
        await artifactStore.SaveAsync("run-5", "spec", "context.json", "{}", CancellationToken.None);
        
        var loggerFactory = LoggerFactory.Create(_ => { });
        var fakeAgent = new FakeAgent();
        var fakeStitch = new FakeStitchClient { IsConfigured = false };
        var fakeAudit = new FakeAuditPanel();

        var run = new Run(
            Id: "run-5",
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
                ["title"] = "Test Feature",
                ["description"] = "Test description",
                ["mode"] = "medida"
            },
            RepoPath: repoDir
        );

        var runner = new DesignPhaseRunner(
            fakeAgent,
            artifactStore,
            loggerFactory.CreateLogger<DesignPhaseRunner>(),
            prompts,
            fakeStitch,
            (auditors, material, ct) => fakeAudit.RunAsync(auditors, material, ct),
            offline: false,
            repoContext: new RepoContext(repoDir, ReadOnly: true));

        // Act
        var result = await runner.ExecuteAsync(run, CancellationToken.None);

        // Assert
        Assert.True(result.Success);
        
        // Verify files were written to runsDir, not repoDir
        var designDirInRuns = Path.Combine(runsDir, run.Id, "design");
        var designDirInRepo = Path.Combine(repoDir, "design");
        
        Assert.True(Directory.Exists(designDirInRuns));
        Assert.False(Directory.Exists(designDirInRepo));
        
        // Check manifest exists in runs dir
        var manifestPath = Path.Combine(designDirInRuns, "manifest.json");
        Assert.True(File.Exists(manifestPath));
        
        var manifest = JsonSerializer.Deserialize<DesignManifest>(File.ReadAllText(manifestPath));
        Assert.NotNull(manifest);
        Assert.Equal("manual", manifest.Status);
    }

    [Fact]
    public async Task GraveFindings_ReworkMaxTwoRounds()
    {
        // Arrange
        using var tempDir = new TempDirectory();
        var promptsDir = Path.Combine(tempDir.DirPath, "prompts", "design");
        Directory.CreateDirectory(promptsDir);
        File.WriteAllText(Path.Combine(promptsDir, "system.md"), "SYSTEM PROMPT");
        File.WriteAllText(Path.Combine(promptsDir, "director.md"), "DIRECTOR PROMPT");
        // Create auditor prompts
        var skillsDir = Path.Combine(tempDir.DirPath, "prompts", "skills", "impeccable");
        Directory.CreateDirectory(skillsDir);
        File.WriteAllText(Path.Combine(skillsDir, "auditor.md"), "AUDITOR PROMPT");
        var skillsDir2 = Path.Combine(tempDir.DirPath, "prompts", "skills", "taste-skill");
        Directory.CreateDirectory(skillsDir2);
        File.WriteAllText(Path.Combine(skillsDir2, "auditor.md"), "AUDITOR PROMPT");
        var judgeDir = Path.Combine(tempDir.DirPath, "prompts", "design");
        Directory.CreateDirectory(judgeDir);
        File.WriteAllText(Path.Combine(judgeDir, "juez.md"), "JUDGE PROMPT");

        var prompts = new PromptLibrary(Path.Combine(tempDir.DirPath, "prompts"));
        var artifactStore = new FakeArtifactStore();
        artifactStore.LoadedContent["run-6/spec/spec.md"] = "# Test Spec\n\nTest specification content.";
        artifactStore.LoadedContent["run-6/spec/criteria.json"] = "{}";
        artifactStore.LoadedContent["run-6/spec/context.json"] = "{}";
        var loggerFactory = LoggerFactory.Create(_ => { });
        var fakeAgent = new FakeAgent();
        var fakeStitch = new FakeStitchClient { IsConfigured = true };
        var fakeAudit = new FakeAuditPanel
        {
            // Always return grave findings to trigger rework
            ReportToReturn = new AuditReport(
                [new AuditFinding("grave", "Rule1", "Evidence1", "Fix1", "auditor1")],
                [],
                1, 0, 0)
        };

        var run = new Run(
            Id: "run-6",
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
                ["title"] = "Test Feature",
                ["description"] = "Test description",
                ["mode"] = "medida"
            },
            RepoPath: tempDir.DirPath
        );

        var runner = new DesignPhaseRunner(
            fakeAgent,
            artifactStore,
            loggerFactory.CreateLogger<DesignPhaseRunner>(),
            prompts,
            fakeStitch,
            (auditors, material, ct) => fakeAudit.RunAsync(auditors, material, ct),
            offline: false,
            repoContext: new RepoContext(tempDir.DirPath, ReadOnly: false));

        // Act
        var result = await runner.ExecuteAsync(run, CancellationToken.None);

        // Assert
        Assert.True(result.Success);
        
        // Stitch should be called 3 times total (initial + 2 rework rounds)
        Assert.Equal(3, fakeStitch.CallCount);
        
        // Audit should be called 3 times (initial + 2 rework rounds)
        Assert.Equal(3, fakeAudit.CallCount);
        
        // Final manifest should show generated (even with grave findings after max rounds)
        Assert.Equal("generated", GetManifestStatus(artifactStore, run.Id));
    }

    [Fact]
    public async Task Success_GeneratesManifestWithScreensAndImages()
    {
        // Arrange
        using var tempDir = new TempDirectory();
        var promptsDir = Path.Combine(tempDir.DirPath, "prompts", "design");
        Directory.CreateDirectory(promptsDir);
        File.WriteAllText(Path.Combine(promptsDir, "system.md"), "SYSTEM PROMPT");
        File.WriteAllText(Path.Combine(promptsDir, "director.md"), "DIRECTOR PROMPT");
        var skillsDir = Path.Combine(tempDir.DirPath, "prompts", "skills", "impeccable");
        Directory.CreateDirectory(skillsDir);
        File.WriteAllText(Path.Combine(skillsDir, "auditor.md"), "AUDITOR PROMPT");
        var judgeDir = Path.Combine(tempDir.DirPath, "prompts", "design");
        Directory.CreateDirectory(judgeDir);
        File.WriteAllText(Path.Combine(judgeDir, "juez.md"), "JUDGE PROMPT");

        var prompts = new PromptLibrary(Path.Combine(tempDir.DirPath, "prompts"));
        var artifactStore = new FakeArtifactStore();
        artifactStore.LoadedContent["run-7/spec/spec.md"] = "# Test Spec\n\nTest specification content.";
        artifactStore.LoadedContent["run-7/spec/criteria.json"] = "{}";
        artifactStore.LoadedContent["run-7/spec/context.json"] = "{}";
        var loggerFactory = LoggerFactory.Create(_ => { });
        var fakeAgent = new FakeAgent();
        var fakeStitch = new FakeStitchClient 
        { 
            IsConfigured = true,
            ResultToReturn = new StitchResult(true, ["screen1.html", "screen2.html"], ["image1.png", "image2.png"], null)
        };
        var fakeAudit = new FakeAuditPanel
        {
            ReportToReturn = new AuditReport([], [], 0, 0, 0)
        };

        var run = new Run(
            Id: "run-7",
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
                ["title"] = "Test Feature",
                ["description"] = "Test description",
                ["mode"] = "medida"
            },
            RepoPath: tempDir.DirPath
        );

        var runner = new DesignPhaseRunner(
            fakeAgent,
            artifactStore,
            loggerFactory.CreateLogger<DesignPhaseRunner>(),
            prompts,
            fakeStitch,
            (auditors, material, ct) => fakeAudit.RunAsync(auditors, material, ct),
            offline: false,
            repoContext: new RepoContext(tempDir.DirPath, ReadOnly: false));

        // Act
        var result = await runner.ExecuteAsync(run, CancellationToken.None);

        // Assert
        Assert.True(result.Success);
        Assert.Equal("generated", GetManifestStatus(artifactStore, run.Id));
        
        var manifestKey = $"{run.Id}/design/manifest.json";
        var manifest = JsonSerializer.Deserialize<DesignManifest>(artifactStore.SavedContent[manifestKey]);
        Assert.NotNull(manifest);
        Assert.Equal("generated", manifest.Status);
        Assert.Equal(["screen1.html", "screen2.html"], manifest.Screens);
        Assert.Equal(["image1.png", "image2.png"], manifest.Images);
        Assert.Null(manifest.Error);
        
        Assert.Equal(1, fakeStitch.CallCount);
        Assert.Equal(1, fakeAudit.CallCount);
    }

    private static string GetManifestStatus(FakeArtifactStore store, string runId)
    {
        var key = $"{runId}/design/manifest.json";
        if (!store.SavedContent.ContainsKey(key))
            return "missing";
        
        var manifest = JsonSerializer.Deserialize<DesignManifest>(store.SavedContent[key]);
        return manifest?.Status ?? "unknown";
    }

    private sealed class DesignManifest
    {
        public string Status { get; set; } = "";
        public string[] Screens { get; set; } = [];
        public string[] Images { get; set; } = [];
        public string? Error { get; set; }
    }
}
