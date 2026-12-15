namespace Factory.Core.Tests;

using Factory.Agents;
using Factory.Core.Abstractions;
using Factory.Core.Models;
using Factory.Core.Services;
using Factory.Orchestration;
using Factory.Orchestration.PhaseRunners;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System.Text.Json;
using Xunit;

public class SpecPhaseTests
{
    private readonly IServiceProvider _services;
    private readonly string _testDataPath;

    public SpecPhaseTests()
    {
        _testDataPath = Path.Combine(Path.GetTempPath(), "factory_test_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(_testDataPath);
        Directory.CreateDirectory(Path.Combine(_testDataPath, "runs"));
        
        // Create prompts directory for PromptLibrary
        var promptsDir = Path.Combine(_testDataPath, "prompts");
        Directory.CreateDirectory(Path.Combine(promptsDir, "spec"));
        File.WriteAllText(Path.Combine(promptsDir, "spec", "system.md"), "TEST SYSTEM PROMPT");
        
        var services = new ServiceCollection();
        services.AddSingleton<IStateStore>(_ => new SqliteStateStore(Path.Combine(_testDataPath, "factory.db")));
        services.AddSingleton<IArtifactStore>(_ => new FileArtifactStore(Path.Combine(_testDataPath, "runs")));
        services.AddSingleton<IPolicyEngine, TestNullPolicyEngine>();
        services.AddSingleton(new PromptLibrary(promptsDir));
        services.AddLogging();
        _services = services.BuildServiceProvider();
        
        ServiceProviderHolder.Provider = _services;
    }

    [Fact]
    public async Task SpecPhase_Offline_GeneratesDeterministicArtifacts()
    {
        // Arrange
        var featureId = "test-feature-" + Guid.NewGuid().ToString("N")[..8];
        var stateStore = _services.GetRequiredService<IStateStore>();
        var artifactStore = _services.GetRequiredService<IArtifactStore>();
        var loggerFactory = _services.GetRequiredService<ILoggerFactory>();

        var run = await stateStore.CreateRunAsync(featureId);
        var offlineAgent = new Factory.Core.Services.OfflineAgent();
        var prompts = _services.GetRequiredService<PromptLibrary>();
        var runner = new SpecPhaseRunner(offlineAgent, artifactStore, loggerFactory.CreateLogger<SpecPhaseRunner>(), prompts);

        // Act - First run
        var result1 = await runner.ExecuteAsync(run, CancellationToken.None);

        // Assert - First run succeeds
        Assert.True(result1.Success);
        Assert.NotNull(result1.OutputPath);
        Assert.NotNull(result1.Artifacts["spec"]);
        Assert.NotNull(result1.Artifacts["criteria"]);
        Assert.NotNull(result1.Artifacts["context"]);

        // Verify artifacts exist and have content
        var spec1 = await artifactStore.LoadAsync(run.Id, "spec", "spec.md", CancellationToken.None);
        var criteria1 = await artifactStore.LoadAsync(run.Id, "spec", "criteria.json", CancellationToken.None);
        var context1 = await artifactStore.LoadAsync(run.Id, "spec", "context.json", CancellationToken.None);

        Assert.NotNull(spec1);
        Assert.NotNull(criteria1);
        Assert.NotNull(context1);
        Assert.Contains("test-feature", spec1);
        Assert.Contains("AC-01", criteria1);

        // Save phase result
        await stateStore.SavePhaseResultAsync(run.Id, RunPhase.Spec, result1);

        // Act - Second run with same feature (should produce identical artifacts)
        var run2 = await stateStore.CreateRunAsync(featureId);
        var result2 = await runner.ExecuteAsync(run2, CancellationToken.None);

        // Assert - Second run succeeds
        Assert.True(result2.Success);

        var spec2 = await artifactStore.LoadAsync(run2.Id, "spec", "spec.md", CancellationToken.None);
        var criteria2 = await artifactStore.LoadAsync(run2.Id, "spec", "criteria.json", CancellationToken.None);
        var context2 = await artifactStore.LoadAsync(run2.Id, "spec", "context.json", CancellationToken.None);

        // Verify deterministic output (same content except timestamps)
        Assert.Equal(NormalizeForComparison(spec1!), NormalizeForComparison(spec2!));
        Assert.Equal(NormalizeForComparison(criteria1!), NormalizeForComparison(criteria2!));
        Assert.Equal(NormalizeForComparison(context1!), NormalizeForComparison(context2!));
    }

    [Fact]
    public async Task SpecPhase_GeneratesValidCriteriaJson()
    {
        // Arrange
        var featureId = "test-criteria-" + Guid.NewGuid().ToString("N")[..8];
        var stateStore = _services.GetRequiredService<IStateStore>();
        var artifactStore = _services.GetRequiredService<IArtifactStore>();
        var loggerFactory = _services.GetRequiredService<ILoggerFactory>();

        var run = await stateStore.CreateRunAsync(featureId);
        var offlineAgent = new Factory.Core.Services.OfflineAgent();
        var prompts = _services.GetRequiredService<PromptLibrary>();
        var runner = new SpecPhaseRunner(offlineAgent, artifactStore, loggerFactory.CreateLogger<SpecPhaseRunner>(), prompts);

        // Act
        var result = await runner.ExecuteAsync(run, CancellationToken.None);

        // Assert
        Assert.True(result.Success);
        
        var criteriaJson = await artifactStore.LoadAsync(run.Id, "spec", "criteria.json", CancellationToken.None);
        Assert.NotNull(criteriaJson);

        var criteria = JsonSerializer.Deserialize<CriteriaJson>(criteriaJson!);
        Assert.NotNull(criteria);
        Assert.Equal(featureId, criteria.FeatureId);
        Assert.NotEmpty(criteria.Criteria);
        
        foreach (var criterion in criteria.Criteria)
        {
            Assert.False(string.IsNullOrEmpty(criterion.Id));
            Assert.False(string.IsNullOrEmpty(criterion.Description));
            Assert.False(string.IsNullOrEmpty(criterion.Script));
            Assert.True(criterion.TimeoutSeconds > 0);
            Assert.Contains(criterion.Type, new[] { "Unit", "Integration", "Performance", "Security", "Contract", "E2E" });
        }
    }

    private string NormalizeForComparison(string? content)
    {
        if (content == null) return "";
        // Remove timestamps and run IDs for comparison
        var normalized = System.Text.RegularExpressions.Regex.Replace(content, @"\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}.\d+Z", "TIMESTAMP");
        // Remove run IDs (hex strings like "run_id": "abc123...")
        normalized = System.Text.RegularExpressions.Regex.Replace(normalized, @"""run_id""\s*:\s*""[a-f0-9]+""", @"""run_id"": ""RUN_ID""");
        // Remove feature IDs in feature_id fields
        normalized = System.Text.RegularExpressions.Regex.Replace(normalized, @"""feature_id""\s*:\s*""[a-f0-9]+""", @"""feature_id"": ""FEATURE_ID""");
        return normalized;
    }

    private record CriteriaJson(string FeatureId, AcceptanceCriterionJson[] Criteria);
    private record AcceptanceCriterionJson(string Id, string Description, string Script, string Type, int TimeoutSeconds);
}
