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

public class PlanPhaseTests
{
    private readonly IServiceProvider _services;
    private readonly string _testDataPath;

    public PlanPhaseTests()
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
    public async Task PlanPhase_Offline_GeneratesDeterministicArtifacts()
    {
        // Arrange - First create spec artifacts
        var featureId = "test-plan-" + Guid.NewGuid().ToString("N")[..8];
        var stateStore = _services.GetRequiredService<IStateStore>();
        var artifactStore = _services.GetRequiredService<IArtifactStore>();
        var loggerFactory = _services.GetRequiredService<ILoggerFactory>();

        var run = await stateStore.CreateRunAsync(featureId);
        
        // Run spec phase first
        var specAgent = new Factory.Core.Services.OfflineAgent();
        var prompts = _services.GetRequiredService<PromptLibrary>();
        var specRunner = new SpecPhaseRunner(specAgent, artifactStore, loggerFactory.CreateLogger<SpecPhaseRunner>(), prompts);
        var specResult = await specRunner.ExecuteAsync(run, CancellationToken.None);
        await stateStore.SavePhaseResultAsync(run.Id, RunPhase.Spec, specResult);

        // Act - First plan run
        var planAgent = new Factory.Core.Services.OfflineAgent();
        var planRunner = new PlanPhaseRunner(planAgent, artifactStore, loggerFactory.CreateLogger<PlanPhaseRunner>());
        var result1 = await planRunner.ExecuteAsync(run, CancellationToken.None);

        // Assert - First run succeeds
        Assert.True(result1.Success);
        Assert.NotNull(result1.OutputPath);
        Assert.NotNull(result1.Artifacts["plan"]);
        Assert.NotNull(result1.Artifacts["tasks"]);
        Assert.NotNull(result1.Artifacts["traceability"]);

        var plan1 = await artifactStore.LoadAsync(run.Id, "plan", "plan.md", CancellationToken.None);
        var tasks1 = await artifactStore.LoadAsync(run.Id, "plan", "tasks.json", CancellationToken.None);
        var traceability1 = await artifactStore.LoadAsync(run.Id, "plan", "traceability.json", CancellationToken.None);

        Assert.NotNull(plan1);
        Assert.NotNull(tasks1);
        Assert.NotNull(traceability1);
        Assert.Contains("test-plan", plan1);

        await stateStore.SavePhaseResultAsync(run.Id, RunPhase.Plan, result1);

        // Act - Second run with same feature (should produce identical artifacts)
        var run2 = await stateStore.CreateRunAsync(featureId);
        
        // Re-run spec phase for run2
        var specResult2 = await specRunner.ExecuteAsync(run2, CancellationToken.None);
        await stateStore.SavePhaseResultAsync(run2.Id, RunPhase.Spec, specResult2);

        var result2 = await planRunner.ExecuteAsync(run2, CancellationToken.None);

        // Assert - Second run succeeds
        Assert.True(result2.Success);

        var plan2 = await artifactStore.LoadAsync(run2.Id, "plan", "plan.md", CancellationToken.None);
        var tasks2 = await artifactStore.LoadAsync(run2.Id, "plan", "tasks.json", CancellationToken.None);
        var traceability2 = await artifactStore.LoadAsync(run2.Id, "plan", "traceability.json", CancellationToken.None);

        // Verify deterministic output
        Assert.Equal(NormalizeForComparison(plan1!), NormalizeForComparison(plan2!));
        Assert.Equal(NormalizeForComparison(tasks1!), NormalizeForComparison(tasks2!));
        Assert.Equal(NormalizeForComparison(traceability1!), NormalizeForComparison(traceability2!));
    }

    [Fact]
    public async Task PlanPhase_GeneratesValidTasksJson()
    {
        // Arrange
        var featureId = "test-tasks-" + Guid.NewGuid().ToString("N")[..8];
        var stateStore = _services.GetRequiredService<IStateStore>();
        var artifactStore = _services.GetRequiredService<IArtifactStore>();
        var loggerFactory = _services.GetRequiredService<ILoggerFactory>();

        var run = await stateStore.CreateRunAsync(featureId);
        
        // Run spec phase first
        var specAgent = new Factory.Core.Services.OfflineAgent();
        var prompts = _services.GetRequiredService<PromptLibrary>();
        var specRunner = new SpecPhaseRunner(specAgent, artifactStore, loggerFactory.CreateLogger<SpecPhaseRunner>(), prompts);
        var specResult = await specRunner.ExecuteAsync(run, CancellationToken.None);
        await stateStore.SavePhaseResultAsync(run.Id, RunPhase.Spec, specResult);

        // Act
        var planAgent = new Factory.Core.Services.OfflineAgent();
        var planRunner = new PlanPhaseRunner(planAgent, artifactStore, loggerFactory.CreateLogger<PlanPhaseRunner>());
        var result = await planRunner.ExecuteAsync(run, CancellationToken.None);

        // Assert
        Assert.True(result.Success);
        
        var tasksJson = await artifactStore.LoadAsync(run.Id, "plan", "tasks.json", CancellationToken.None);
        Assert.NotNull(tasksJson);

        var tasks = JsonSerializer.Deserialize<TaskJson[]>(tasksJson!);
        Assert.NotNull(tasks);
        Assert.NotEmpty(tasks);
        
        foreach (var task in tasks)
        {
            Assert.False(string.IsNullOrEmpty(task.Id));
            Assert.False(string.IsNullOrEmpty(task.Title));
            Assert.Contains(task.Type, new[] { "Implementation", "Test", "Refactor", "Documentation", "Configuration" });
            Assert.NotNull(task.Files);
            Assert.Contains(task.EstimatedEffort, new[] { "XS", "S", "M", "L", "XL" });
            Assert.NotNull(task.DependsOn);
        }
    }

    [Fact]
    public async Task PlanPhase_GeneratesValidTraceabilityJson()
    {
        // Arrange
        var featureId = "test-trace-" + Guid.NewGuid().ToString("N")[..8];
        var stateStore = _services.GetRequiredService<IStateStore>();
        var artifactStore = _services.GetRequiredService<IArtifactStore>();
        var loggerFactory = _services.GetRequiredService<ILoggerFactory>();

        var run = await stateStore.CreateRunAsync(featureId);
        
        // Run spec phase first
        var specAgent = new Factory.Core.Services.OfflineAgent();
        var prompts = _services.GetRequiredService<PromptLibrary>();
        var specRunner = new SpecPhaseRunner(specAgent, artifactStore, loggerFactory.CreateLogger<SpecPhaseRunner>(), prompts);
        var specResult = await specRunner.ExecuteAsync(run, CancellationToken.None);
        await stateStore.SavePhaseResultAsync(run.Id, RunPhase.Spec, specResult);

        // Act
        var planAgent = new Factory.Core.Services.OfflineAgent();
        var planRunner = new PlanPhaseRunner(planAgent, artifactStore, loggerFactory.CreateLogger<PlanPhaseRunner>());
        var result = await planRunner.ExecuteAsync(run, CancellationToken.None);

        // Assert
        Assert.True(result.Success);
        
        var traceabilityJson = await artifactStore.LoadAsync(run.Id, "plan", "traceability.json", CancellationToken.None);
        Assert.NotNull(traceabilityJson);

        var traceability = JsonSerializer.Deserialize<TraceabilityLinkJson[]>(traceabilityJson!);
        Assert.NotNull(traceability);
        Assert.NotEmpty(traceability);
        
        foreach (var link in traceability)
        {
            Assert.False(string.IsNullOrEmpty(link.CriterionId));
            Assert.NotNull(link.TaskIds);
            Assert.NotEmpty(link.TaskIds);
        }
    }

    private string NormalizeForComparison(string? content)
    {
        if (content == null) return "";
        var normalized = System.Text.RegularExpressions.Regex.Replace(content, @"\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}.\d+Z", "TIMESTAMP");
        normalized = System.Text.RegularExpressions.Regex.Replace(normalized, @"""run_id""\s*:\s*""[a-f0-9]+""", @"""run_id"": ""RUN_ID""");
        normalized = System.Text.RegularExpressions.Regex.Replace(normalized, @"""feature_id""\s*:\s*""[a-f0-9]+""", @"""feature_id"": ""FEATURE_ID""");
        return normalized;
    }

    private record TaskJson(string Id, string Title, string Type, string[] Files, string TestFilter, string[] DependsOn, string EstimatedEffort, Dictionary<string, object> Context);
    private record TraceabilityLinkJson(string CriterionId, string[] TaskIds);
}
