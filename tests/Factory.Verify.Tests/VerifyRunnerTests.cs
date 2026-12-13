namespace Factory.Verify.Tests;

using Factory.Core.Abstractions;
using Factory.Core.Models;
using Factory.Core.Services;
using Factory.Orchestration;
using Factory.Verify;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System.Text.Json;
using Xunit;

public class VerifyRunnerTests
{
    private readonly IServiceProvider _services;
    private readonly string _testDataPath;

    public VerifyRunnerTests()
    {
        _testDataPath = Path.Combine(Path.GetTempPath(), "factory_verify_test_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(_testDataPath);
        Directory.CreateDirectory(Path.Combine(_testDataPath, "runs"));
        var services = new ServiceCollection();
        services.AddSingleton<IStateStore>(_ => new SqliteStateStore(Path.Combine(_testDataPath, "factory.db")));
        services.AddSingleton<IArtifactStore>(_ => new FileArtifactStore(Path.Combine(_testDataPath, "runs")));
        services.AddSingleton<IPolicyEngine, TestNullPolicyEngine>();
        services.AddLogging();
        _services = services.BuildServiceProvider();
    }

    [Fact]
    public async Task VerifyPhase_PassingCriterion_ReturnsSuccessAndWritesTestResults()
    {
        // Arrange
        var featureId = "test-verify-pass-" + Guid.NewGuid().ToString("N")[..8];
        var stateStore = _services.GetRequiredService<IStateStore>();
        var artifactStore = _services.GetRequiredService<IArtifactStore>();
        var loggerFactory = _services.GetRequiredService<ILoggerFactory>();

        var run = await stateStore.CreateRunAsync(featureId);
        
        // Create criteria with a passing script (echo command)
        var passCommand = OperatingSystem.IsWindows() ? "cmd /c echo hello" : "echo hello";
        var criteria = new CriteriaJson(featureId, new[]
        {
            new AcceptanceCriterionJson("AC-01", "Echo test", passCommand, "Unit", 10)
        });
        var criteriaJson = JsonSerializer.Serialize(criteria, new JsonSerializerOptions { WriteIndented = true });
        await artifactStore.SaveAsync(run.Id, "spec", "criteria.json", criteriaJson, CancellationToken.None);

        // Act
        var runner = new VerifyPhaseRunner(artifactStore, loggerFactory.CreateLogger<VerifyPhaseRunner>());
        var result = await runner.ExecuteAsync(run, CancellationToken.None);

        // Assert
        Assert.True(result.Success);
        Assert.True((bool)result.Artifacts["all_passed"]);
        
        // Verify test-results.json was written
        var testResultsContent = await artifactStore.LoadAsync(run.Id, "verify", "test-results.json", CancellationToken.None);
        Assert.NotNull(testResultsContent);
        
        var testResults = JsonSerializer.Deserialize<VerifyResult>(testResultsContent!);
        Assert.NotNull(testResults);
        Assert.True(testResults.AllPassed);
        Assert.Single(testResults.Results);
        Assert.True(testResults.Results[0].Passed);
        Assert.Equal("AC-01", testResults.Results[0].CriterionId);
        Assert.Empty(testResults.Gaps);
    }

    [Fact]
    public async Task VerifyPhase_FailingCriterion_ReturnsFailureAndWritesGaps()
    {
        // Arrange
        var featureId = "test-verify-fail-" + Guid.NewGuid().ToString("N")[..8];
        var stateStore = _services.GetRequiredService<IStateStore>();
        var artifactStore = _services.GetRequiredService<IArtifactStore>();
        var loggerFactory = _services.GetRequiredService<ILoggerFactory>();

        var run = await stateStore.CreateRunAsync(featureId);
        
        // Create criteria with a failing script (exit code 1)
        var failCommand = OperatingSystem.IsWindows() ? "cmd /c exit /b 1" : "exit 1";
        var criteria = new CriteriaJson(featureId, new[]
        {
            new AcceptanceCriterionJson("AC-01", "Failing test", failCommand, "Unit", 10)
        });
        var criteriaJson = JsonSerializer.Serialize(criteria, new JsonSerializerOptions { WriteIndented = true });
        await artifactStore.SaveAsync(run.Id, "spec", "criteria.json", criteriaJson, CancellationToken.None);

        // Act
        var runner = new VerifyPhaseRunner(artifactStore, loggerFactory.CreateLogger<VerifyPhaseRunner>());
        var result = await runner.ExecuteAsync(run, CancellationToken.None);

        // Assert
        Assert.False(result.Success);
        Assert.False((bool)result.Artifacts["all_passed"]);
        
        // Verify test-results.json was written with failure
        var testResultsContent = await artifactStore.LoadAsync(run.Id, "verify", "test-results.json", CancellationToken.None);
        Assert.NotNull(testResultsContent);
        
        var testResults = JsonSerializer.Deserialize<VerifyResult>(testResultsContent!);
        Assert.NotNull(testResults);
        Assert.False(testResults.AllPassed);
        Assert.Single(testResults.Results);
        Assert.False(testResults.Results[0].Passed);
        Assert.Equal("AC-01", testResults.Results[0].CriterionId);
        
        // Verify gaps.json was written
        var gapsContent = await artifactStore.LoadAsync(run.Id, "verify", "gaps.json", CancellationToken.None);
        Assert.NotNull(gapsContent);
        
        var gaps = JsonSerializer.Deserialize<Gap[]>(gapsContent!);
        Assert.NotNull(gaps);
        Assert.Single(gaps);
        Assert.Equal("AC-01", gaps[0].CriterionId);
    }

    [Fact]
    public async Task VerifyPhase_TimeoutCriterion_ReturnsFailureWithTimeoutError()
    {
        // Arrange
        var featureId = "test-verify-timeout-" + Guid.NewGuid().ToString("N")[..8];
        var stateStore = _services.GetRequiredService<IStateStore>();
        var artifactStore = _services.GetRequiredService<IArtifactStore>();
        var loggerFactory = _services.GetRequiredService<ILoggerFactory>();

        var run = await stateStore.CreateRunAsync(featureId);
        
        // Create criteria with a long-running script that will timeout
        // Use ping on Windows (takes ~10s for 11 pings) or sleep on Linux
        var timeoutCommand = OperatingSystem.IsWindows() 
            ? "cmd /c ping -n 11 127.0.0.1" 
            : "/bin/sh -c 'sleep 10'";
        var criteria = new CriteriaJson(featureId, new[]
        {
            new AcceptanceCriterionJson("AC-01", "Timeout test", timeoutCommand, "Unit", 1)
        });
        var criteriaJson = JsonSerializer.Serialize(criteria, new JsonSerializerOptions { WriteIndented = true });
        await artifactStore.SaveAsync(run.Id, "spec", "criteria.json", criteriaJson, CancellationToken.None);

        // Act
        var runner = new VerifyPhaseRunner(artifactStore, loggerFactory.CreateLogger<VerifyPhaseRunner>());
        var result = await runner.ExecuteAsync(run, CancellationToken.None);

        // Assert
        Assert.False(result.Success);
        Assert.False((bool)result.Artifacts["all_passed"]);
        
        // Verify test-results.json was written with timeout error
        var testResultsContent = await artifactStore.LoadAsync(run.Id, "verify", "test-results.json", CancellationToken.None);
        Assert.NotNull(testResultsContent);
        
        var testResults = JsonSerializer.Deserialize<VerifyResult>(testResultsContent!);
        Assert.NotNull(testResults);
        Assert.False(testResults.AllPassed);
        Assert.Single(testResults.Results);
        Assert.False(testResults.Results[0].Passed);
        // Error should indicate timeout (process killed)
        Assert.NotNull(testResults.Results[0].Error);
        Assert.NotEmpty(testResults.Results[0].Error!);
    }

    [Fact]
    public async Task VerifyPhase_MultipleCriteria_AllPassedOnlyIfAllPass()
    {
        // Arrange
        var featureId = "test-verify-multi-" + Guid.NewGuid().ToString("N")[..8];
        var stateStore = _services.GetRequiredService<IStateStore>();
        var artifactStore = _services.GetRequiredService<IArtifactStore>();
        var loggerFactory = _services.GetRequiredService<ILoggerFactory>();

        var run = await stateStore.CreateRunAsync(featureId);
        
        // Create criteria: one pass, one fail
        var passCommand = OperatingSystem.IsWindows() ? "cmd /c echo pass" : "echo pass";
        var failCommand = OperatingSystem.IsWindows() ? "cmd /c exit /b 1" : "exit 1";
        var criteria = new CriteriaJson(featureId, new[]
        {
            new AcceptanceCriterionJson("AC-01", "Passing test", passCommand, "Unit", 10),
            new AcceptanceCriterionJson("AC-02", "Failing test", failCommand, "Unit", 10)
        });
        var criteriaJson = JsonSerializer.Serialize(criteria, new JsonSerializerOptions { WriteIndented = true });
        await artifactStore.SaveAsync(run.Id, "spec", "criteria.json", criteriaJson, CancellationToken.None);

        // Act
        var runner = new VerifyPhaseRunner(artifactStore, loggerFactory.CreateLogger<VerifyPhaseRunner>());
        var result = await runner.ExecuteAsync(run, CancellationToken.None);

        // Assert
        Assert.False(result.Success);
        Assert.False((bool)result.Artifacts["all_passed"]);
        
        var testResultsContent = await artifactStore.LoadAsync(run.Id, "verify", "test-results.json", CancellationToken.None);
        Assert.NotNull(testResultsContent);
        var testResults = JsonSerializer.Deserialize<VerifyResult>(testResultsContent!);
        Assert.NotNull(testResults);
        
        Assert.Equal(2, testResults!.Results.Length);
        Assert.Contains(testResults.Results, r => r.CriterionId == "AC-01" && r.Passed);
        Assert.Contains(testResults.Results, r => r.CriterionId == "AC-02" && !r.Passed);
    }

    private record CriteriaJson(string FeatureId, AcceptanceCriterionJson[] Criteria);
    private record AcceptanceCriterionJson(string Id, string Description, string Script, string Type, int TimeoutSeconds);
}