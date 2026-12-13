namespace Factory.Core.Tests;

using Factory.Core;
using Factory.Core.Abstractions;
using Factory.Core.Models;
using Factory.Core.Services;
using Factory.Git;
using Factory.Orchestration;
using Factory.Orchestration.PhaseRunners;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System.Text.Json;
using Xunit;

public class ReadOnlyModeTests
{
    [Fact]
    public async Task ReadOnlyGitService_CommitAsync_DoesNotCallInnerService()
    {
        // Arrange
        var callCounts = new CallCounts();
        var inner = new TrackingGitService(callCounts);
        var readOnly = new ReadOnlyGitService(inner);

        // Act
        var result = await readOnly.CommitAsync("test commit", CancellationToken.None);

        // Assert
        Assert.Equal(string.Empty, result);
        Assert.Equal(0, callCounts.CommitCount);
    }

    [Fact]
    public async Task ReadOnlyGitService_PushBranchAsync_DoesNotCallInnerService()
    {
        // Arrange
        var callCounts = new CallCounts();
        var inner = new TrackingGitService(callCounts);
        var readOnly = new ReadOnlyGitService(inner);

        // Act
        await readOnly.PushBranchAsync("feature/test", CancellationToken.None);

        // Assert
        Assert.Equal(0, callCounts.PushCount);
    }

    [Fact]
    public async Task ReadOnlyGitService_CreateBranchAsync_DoesNotCallInnerService_ReturnsBranchName()
    {
        // Arrange
        var callCounts = new CallCounts();
        var inner = new TrackingGitService(callCounts);
        var readOnly = new ReadOnlyGitService(inner);

        // Act
        var result = await readOnly.CreateBranchAsync("feature/test", CancellationToken.None);

        // Assert
        Assert.Equal("feature/test", result);
        Assert.Equal(0, callCounts.CreateBranchCount);
    }

    [Fact]
    public async Task ReadOnlyGitService_ReadOperations_DelegateToInnerService()
    {
        // Arrange
        var callCounts = new CallCounts();
        var inner = new TrackingGitService(callCounts);
        var readOnly = new ReadOnlyGitService(inner);

        // Act
        await readOnly.IsRepositoryAsync(CancellationToken.None);
        await readOnly.GetDiffAsync("main", CancellationToken.None);
        await readOnly.HasUncommittedChangesAsync(CancellationToken.None);

        // Assert
        Assert.Equal(1, callCounts.IsRepoCount);
        Assert.Equal(1, callCounts.GetDiffCount);
        Assert.Equal(1, callCounts.HasChangesCount);
    }

    [Fact]
    public async Task BuildPhaseRunner_ReadOnlyMode_ProducesProposedMdAndDoesNotModifyFiles()
    {
        // Arrange
        var tempDir = Path.Combine(Path.GetTempPath(), "factory_build_test_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tempDir);
        Directory.CreateDirectory(Path.Combine(tempDir, "src"));
        
        var testFile = Path.Combine(tempDir, "src", "Example.cs");
        File.WriteAllText(testFile, "// Original content\npublic class Example { }");

        // Calculate initial hash of all files
        var initialHash = ComputeDirectoryHash(tempDir);

        try
        {
            var testDataPath = Path.Combine(Path.GetTempPath(), "factory_testdata_" + Guid.NewGuid().ToString("N")[..8]);
            Directory.CreateDirectory(testDataPath);
            Directory.CreateDirectory(Path.Combine(testDataPath, "runs"));

            var services = new ServiceCollection();
            services.AddSingleton<IStateStore>(_ => new SqliteStateStore(Path.Combine(testDataPath, "factory.db")));
            services.AddSingleton<IArtifactStore>(_ => new FileArtifactStore(Path.Combine(testDataPath, "runs")));
            services.AddSingleton<IPolicyEngine, TestNullPolicyEngine>();
            services.AddLogging();
            var serviceProvider = services.BuildServiceProvider();

            var artifactStore = serviceProvider.GetRequiredService<IArtifactStore>();
            var policyEngine = serviceProvider.GetRequiredService<IPolicyEngine>();
            var loggerFactory = serviceProvider.GetRequiredService<ILoggerFactory>();

            var repoContext = new RepoContext(tempDir, ReadOnly: true);
            var buildAgent = new OfflineAgent();
            var runner = new BuildPhaseRunner(buildAgent, artifactStore, policyEngine, loggerFactory.CreateLogger<BuildPhaseRunner>(), 2, repoContext);

            // Create a run with plan artifacts
            var stateStore = serviceProvider.GetRequiredService<IStateStore>();
            var run = await stateStore.CreateRunAsync("test-feature");

            // Create minimal plan artifacts
            var tasks = new[]
            {
                new TaskJson("T1", "Task 1", "Code", new[] { "src/Example.cs" }, "Test1", Array.Empty<string>(), "S", new Dictionary<string, object>()),
                new TaskJson("T2", "Task 2", "Code", new[] { "src/Another.cs" }, "Test2", new[] { "T1" }, "M", new Dictionary<string, object>())
            };
            var tasksJson = JsonSerializer.Serialize(tasks);
            await artifactStore.SaveAsync(run.Id, "plan", "tasks.json", tasksJson, CancellationToken.None);
            await artifactStore.SaveAsync(run.Id, "spec", "spec.md", "# Spec\nTest spec", CancellationToken.None);
            await artifactStore.SaveAsync(run.Id, "spec", "context.json", "{}", CancellationToken.None);

            // Act
            var result = await runner.ExecuteAsync(run, CancellationToken.None);

            // Assert
            Assert.True(result.Success);
            Assert.NotNull(result.OutputPath);
            Assert.Contains("proposed.md", result.OutputPath);

            // Verify proposed.md was created
            var proposedContent = await artifactStore.LoadAsync(run.Id, "build", "proposed.md", CancellationToken.None);
            Assert.NotNull(proposedContent);
            Assert.Contains("Task 1", proposedContent);
            Assert.Contains("Task 2", proposedContent);
            Assert.Contains("src/Example.cs", proposedContent);
            Assert.Contains("src/Another.cs", proposedContent);

            // Verify no files were modified in the repo
            var finalHash = ComputeDirectoryHash(tempDir);
            Assert.Equal(initialHash, finalHash);
        }
        finally
        {
            Directory.Delete(tempDir, true);
        }
    }

    private static string ComputeDirectoryHash(string directory)
    {
        var files = Directory.GetFiles(directory, "*", SearchOption.AllDirectories)
            .OrderBy(f => f)
            .ToArray();

        using var sha256 = System.Security.Cryptography.SHA256.Create();
        foreach (var file in files)
        {
            var relativePath = Path.GetRelativePath(directory, file);
            var pathBytes = System.Text.Encoding.UTF8.GetBytes(relativePath);
            sha256.TransformBlock(pathBytes, 0, pathBytes.Length, pathBytes, 0);

            var content = File.ReadAllBytes(file);
            sha256.TransformBlock(content, 0, content.Length, content, 0);
        }
        sha256.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
        return Convert.ToHexString(sha256.Hash!);
    }

    private sealed class CallCounts
    {
        public int IsRepoCount { get; set; }
        public int GetDiffCount { get; set; }
        public int CommitCount { get; set; }
        public int PushCount { get; set; }
        public int CreateBranchCount { get; set; }
        public int HasChangesCount { get; set; }
    }

    private sealed class TrackingGitService : IGitService
    {
        private readonly CallCounts _counts;

        public TrackingGitService(CallCounts counts)
        {
            _counts = counts;
        }

        public Task<bool> IsRepositoryAsync(CancellationToken ct = default)
        {
            _counts.IsRepoCount++;
            return Task.FromResult(true);
        }

        public Task<string> GetDiffAsync(string baseBranch = "main", CancellationToken ct = default)
        {
            _counts.GetDiffCount++;
            return Task.FromResult("diff");
        }

        public Task<string> CommitAsync(string message, CancellationToken ct = default)
        {
            _counts.CommitCount++;
            return Task.FromResult("abc123");
        }

        public Task PushBranchAsync(string branchName, CancellationToken ct = default)
        {
            _counts.PushCount++;
            return Task.CompletedTask;
        }

        public Task<string> CreateBranchAsync(string branchName, CancellationToken ct = default)
        {
            _counts.CreateBranchCount++;
            return Task.FromResult(branchName);
        }

        public Task<bool> HasUncommittedChangesAsync(CancellationToken ct = default)
        {
            _counts.HasChangesCount++;
            return Task.FromResult(false);
        }
    }

    // Test doubles from existing tests
    private sealed class TestNullPolicyEngine : IPolicyEngine
    {
        public Task<PolicyDecision> EvaluateAsync(string policy, object input, CancellationToken ct = default) => Task.FromResult(new PolicyDecision(true, [], new()));
        public Task<PolicyDecision> EvaluateAsync(string policy, string inputJson, CancellationToken ct = default) => Task.FromResult(new PolicyDecision(true, [], new()));
        public Task<bool> IsAllowedAsync(string agent, string action, object resource, CancellationToken ct = default) => Task.FromResult(true);
    }

    private sealed class OfflineAgent : IAgent
    {
        public string Name => "offline";
        public string Model => "offline";

        public Task<string> ExecuteAsync(string prompt, Dictionary<string, object> context, CancellationToken ct = default)
        {
            return Task.FromResult($"// Offline diff for {context.GetValueOrDefault("task")}\n--- a/file.cs\n+++ b/file.cs\n@@ -1,3 +1,4 @@\n+// Added line\n public class Test {{ }}");
        }

        public Task<T> ExecuteStructuredAsync<T>(string prompt, Dictionary<string, object> context, CancellationToken ct = default) where T : class
        {
            throw new NotImplementedException();
        }
    }

    private record TaskJson(string Id, string Title, string Type, string[] Files, string TestFilter, string[] DependsOn, string EstimatedEffort, Dictionary<string, object> Context);
}