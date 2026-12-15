namespace Factory.Core.Tests;

using Factory.Agents;
using Factory.Core.Abstractions;
using Factory.Core.Models;
using Factory.Core.Services;
using Factory.Orchestration;
using Factory.Orchestration.PhaseRunners;
using Factory.Review;
using Factory.Ship;
using Factory.Learn;
using Factory.Verify;
using Factory.Git;
using Factory.Integrations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System.Text.Json;
using Xunit;

public class ShipLearnOfflineTests
{
    private readonly IServiceProvider _services;
    private readonly string _testDataPath;

    public ShipLearnOfflineTests()
    {
        _testDataPath = Path.Combine(Path.GetTempPath(), "factory_shiplearn_test_" + Guid.NewGuid().ToString("N")[..8]);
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
        services.AddSingleton<IGitService>(_ => new TestGitService());
        services.AddSingleton<IModelRouter>(_ => new OfflineModelRouter());
        services.AddSingleton(new PromptLibrary(promptsDir));
        services.AddLogging();
        _services = services.BuildServiceProvider();
    }

    [Fact]
    public async Task ShipPhase_Offline_GeneratesPrMdAndQaNotes()
    {
        // Arrange - Set up a complete run with spec, plan, build, review, verify
        var featureId = "test-ship-" + Guid.NewGuid().ToString("N")[..8];
        var stateStore = _services.GetRequiredService<IStateStore>();
        var artifactStore = _services.GetRequiredService<IArtifactStore>();
        var loggerFactory = _services.GetRequiredService<ILoggerFactory>();

        var run = await stateStore.CreateRunAsync(featureId);
        
        // Run spec phase
        var specAgent = new Factory.Core.Services.OfflineAgent();
        var prompts = _services.GetRequiredService<PromptLibrary>();
        var specRunner = new SpecPhaseRunner(specAgent, artifactStore, loggerFactory.CreateLogger<SpecPhaseRunner>(), prompts);
        var specResult = await specRunner.ExecuteAsync(run, CancellationToken.None);
        await stateStore.SavePhaseResultAsync(run.Id, RunPhase.Spec, specResult);

        // Run plan phase
        var planAgent = new Factory.Core.Services.OfflineAgent();
        var planRunner = new PlanPhaseRunner(planAgent, artifactStore, loggerFactory.CreateLogger<PlanPhaseRunner>());
        var planResult = await planRunner.ExecuteAsync(run, CancellationToken.None);
        await stateStore.SavePhaseResultAsync(run.Id, RunPhase.Plan, planResult);

        // Run build phase (need a fake diff for review)
        var buildAgent = new Factory.Core.Services.OfflineAgent();
        var buildRunner = new BuildPhaseRunner(buildAgent, artifactStore, _services.GetRequiredService<IPolicyEngine>(), loggerFactory.CreateLogger<BuildPhaseRunner>(), 2);
        var buildResult = await buildRunner.ExecuteAsync(run, CancellationToken.None);
        
        // Create a fake diff for review
        var fakeDiff = @"--- a/src/Test/Example.cs
+++ b/src/Test/Example.cs
@@ -1,3 +1,8 @@
+public class Example
+{
+    public string Process(string input)
+    {
+        return input.ToUpper();
+    }
+}
";
        await artifactStore.SaveAsync(run.Id, "build", "git_diff.patch", fakeDiff, CancellationToken.None);
        
        var buildPhaseResult = new PhaseResult(
            Success: true,
            OutputPath: "commit-msg",
            ErrorMessage: null,
            Duration: TimeSpan.FromSeconds(1),
            Artifacts: new Dictionary<string, object> { ["task_results"] = new List<object>(), ["commit_message"] = "feat: test" });
        await stateStore.SavePhaseResultAsync(run.Id, RunPhase.Build, buildPhaseResult);

        // Run review phase (offline)
        var reviewFindings = new[]
        {
            new Finding(
                Id: "finding-ship-001",
                File: "src/Test/Example.cs",
                Line: 4,
                Severity: Severity.Concern,
                Category: Category.Correctness,
                Title: "Missing null check",
                Evidence: "Method Process(string input) does not validate input",
                SuggestedFix: "Add null guard",
                PatternRef: "patterns/correctness-null-guard.md",
                AdversarialVerdict: AdversarialVerdict.Confirmed)
        };
        var review = OfflineReview.Run(run.Id, run.FeatureId, reviewFindings);
        
        var reviewJson = JsonSerializer.Serialize(review, new JsonSerializerOptions { WriteIndented = true });
        var reviewMd = ReviewReconciler.RenderMarkdown(review);
        await artifactStore.SaveAsync(run.Id, "review", "review.json", reviewJson, CancellationToken.None);
        await artifactStore.SaveAsync(run.Id, "review", "review.md", reviewMd, CancellationToken.None);
        
        var reviewPhaseResult = new PhaseResult(
            Success: true,
            OutputPath: "review.json",
            ErrorMessage: null,
            Duration: TimeSpan.FromSeconds(1),
            Artifacts: new Dictionary<string, object> { ["review"] = "review.json" });
        await stateStore.SavePhaseResultAsync(run.Id, RunPhase.Review, reviewPhaseResult);

        // Run verify phase
        var verifyCriteria = new CriteriaJson(featureId, new[]
        {
            new AcceptanceCriterionJson("AC-01", "Test passes", "cmd /c echo pass", "Unit", 10)
        });
        var verifyCriteriaJson = JsonSerializer.Serialize(verifyCriteria, new JsonSerializerOptions { WriteIndented = true });
        await artifactStore.SaveAsync(run.Id, "spec", "criteria.json", verifyCriteriaJson, CancellationToken.None);
        
        var verifyRunner = new VerifyPhaseRunner(artifactStore, loggerFactory.CreateLogger<VerifyPhaseRunner>());
        var verifyResult = await verifyRunner.ExecuteAsync(run, CancellationToken.None);
        await stateStore.SavePhaseResultAsync(run.Id, RunPhase.Verify, verifyResult);

        // Act - Run ship phase offline
        var shipRunner = new ShipPhaseRunner(
            artifactStore,
            _services.GetRequiredService<IGitService>(),
            new TestLinearClient(),
            new TestGitHubClient(),
            loggerFactory.CreateLogger<ShipPhaseRunner>());

        var shipResult = await shipRunner.ExecuteAsync(run, CancellationToken.None);

        // Assert
        Assert.True(shipResult.Success);
        
        // Verify pr.md was generated
        var prMd = await artifactStore.LoadAsync(run.Id, "ship", "pr.md", CancellationToken.None);
        Assert.NotNull(prMd);
        Assert.Contains(featureId, prMd);
        // PR body contains feature info and review/verify summary
        Assert.Contains("Feature:", prMd);
        Assert.Contains("Summary", prMd);
        
        // Verify qa-notes.md was generated
        var qaNotes = await artifactStore.LoadAsync(run.Id, "ship", "qa-notes.md", CancellationToken.None);
        Assert.NotNull(qaNotes);
        Assert.Contains("QA Notes", qaNotes);
        Assert.Contains(featureId, qaNotes);
        Assert.Contains("click por click", qaNotes);
    }

    [Fact]
    public async Task LearnPhase_Offline_GeneratesPatternsAndRegressionTests()
    {
        // Arrange - Set up a complete run through ship phase
        var featureId = "test-learn-" + Guid.NewGuid().ToString("N")[..8];
        var stateStore = _services.GetRequiredService<IStateStore>();
        var artifactStore = _services.GetRequiredService<IArtifactStore>();
        var loggerFactory = _services.GetRequiredService<ILoggerFactory>();

        var run = await stateStore.CreateRunAsync(featureId);
        
        // Run through all phases quickly (spec, plan, build, review, verify, ship)
        var specAgent = new Factory.Core.Services.OfflineAgent();
        var prompts = _services.GetRequiredService<PromptLibrary>();
        var specRunner = new SpecPhaseRunner(specAgent, artifactStore, loggerFactory.CreateLogger<SpecPhaseRunner>(), prompts);
        await stateStore.SavePhaseResultAsync(run.Id, RunPhase.Spec, await specRunner.ExecuteAsync(run, CancellationToken.None));

        var planAgent = new Factory.Core.Services.OfflineAgent();
        var planRunner = new PlanPhaseRunner(planAgent, artifactStore, loggerFactory.CreateLogger<PlanPhaseRunner>());
        await stateStore.SavePhaseResultAsync(run.Id, RunPhase.Plan, await planRunner.ExecuteAsync(run, CancellationToken.None));

        var buildAgent = new Factory.Core.Services.OfflineAgent();
        var buildRunner = new BuildPhaseRunner(buildAgent, artifactStore, _services.GetRequiredService<IPolicyEngine>(), loggerFactory.CreateLogger<BuildPhaseRunner>(), 2);
        var buildResult = await buildRunner.ExecuteAsync(run, CancellationToken.None);
        var fakeDiff = @"--- a/src/Test/Example.cs
+++ b/src/Test/Example.cs
@@ -1,3 +1,8 @@
+public class Example
+{
+    public string Process(string input)
+    {
+        return input.ToUpper();
+    }
+}
";
        await artifactStore.SaveAsync(run.Id, "build", "git_diff.patch", fakeDiff, CancellationToken.None);
        await stateStore.SavePhaseResultAsync(run.Id, RunPhase.Build, new PhaseResult(true, "commit", null, TimeSpan.FromSeconds(1), new()));

        // Review with a confirmed blocker/concern for learn to pick up
        var reviewFindings = new[]
        {
            new Finding(
                Id: "finding-learn-001",
                File: "src/Test/Example.cs",
                Line: 4,
                Severity: Severity.Concern,
                Category: Category.Correctness,
                Title: "Missing null check on input",
                Evidence: "Method Process(string input) does not validate input before use",
                SuggestedFix: "Add null guard at method start: if (input == null) throw new ArgumentNullException(nameof(input));",
                PatternRef: "patterns/correctness-null-guard.md",
                AdversarialVerdict: AdversarialVerdict.Confirmed)
        };
        var review = OfflineReview.Run(run.Id, run.FeatureId, reviewFindings);
        var reviewJson = JsonSerializer.Serialize(review, new JsonSerializerOptions { WriteIndented = true });
        await artifactStore.SaveAsync(run.Id, "review", "review.json", reviewJson, CancellationToken.None);
        await stateStore.SavePhaseResultAsync(run.Id, RunPhase.Review, new PhaseResult(true, "review.json", null, TimeSpan.FromSeconds(1), new()));

        var verifyCriteria = new CriteriaJson(featureId, new[]
        {
            new AcceptanceCriterionJson("AC-01", "Test passes", "cmd /c echo pass", "Unit", 10)
        });
        var verifyCriteriaJson = JsonSerializer.Serialize(verifyCriteria, new JsonSerializerOptions { WriteIndented = true });
        await artifactStore.SaveAsync(run.Id, "spec", "criteria.json", verifyCriteriaJson, CancellationToken.None);
        
        var verifyRunner = new VerifyPhaseRunner(artifactStore, loggerFactory.CreateLogger<VerifyPhaseRunner>());
        await stateStore.SavePhaseResultAsync(run.Id, RunPhase.Verify, await verifyRunner.ExecuteAsync(run, CancellationToken.None));

        // Ship phase
        var shipRunner = new ShipPhaseRunner(
            artifactStore,
            _services.GetRequiredService<IGitService>(),
            new TestLinearClient(),
            new TestGitHubClient(),
            loggerFactory.CreateLogger<ShipPhaseRunner>());
        await stateStore.SavePhaseResultAsync(run.Id, RunPhase.Ship, await shipRunner.ExecuteAsync(run, CancellationToken.None));

        // Act - Run learn phase offline
        var modelRouter = _services.GetRequiredService<IModelRouter>();
        var learnRunner = new LearnPhaseRunner(artifactStore, modelRouter, loggerFactory.CreateLogger<LearnPhaseRunner>());
        var learnResult = await learnRunner.ExecuteAsync(run, CancellationToken.None);

        // Assert
        if (!learnResult.Success)
        {
            Assert.Fail($"Learn phase failed: {learnResult.ErrorMessage ?? "No error message"}");
        }
        Assert.True(learnResult.Success);
        
        // Verify learn.json was generated
        var learnJsonContent = await artifactStore.LoadAsync(run.Id, "learn", "learn.json", CancellationToken.None);
        Assert.NotNull(learnJsonContent);
        
        var learnResult_obj = JsonSerializer.Deserialize<LearnResult>(learnJsonContent!);
        Assert.NotNull(learnResult_obj);
        Assert.NotEmpty(learnResult_obj.Patterns);
        Assert.NotEmpty(learnResult_obj.RegressionTests);
        
        // Verify pattern files
        foreach (var pattern in learnResult_obj.Patterns)
        {
            var patternPath = $"patterns/{pattern.Category.ToLower()}-{pattern.Slug}.md";
            var patternMd = await artifactStore.LoadAsync(run.Id, "learn", patternPath, CancellationToken.None);
            Assert.NotNull(patternMd);
            Assert.Contains(pattern.Title, patternMd);
        }
        
        // Verify regression test files
        foreach (var test in learnResult_obj.RegressionTests)
        {
            var testPath = $"tests/regression/{test.Id}.cs";
            var testCode = await artifactStore.LoadAsync(run.Id, "learn", testPath, CancellationToken.None);
            Assert.NotNull(testCode);
            Assert.Contains("Regression", testCode);
        }
    }

    private record CriteriaJson(string FeatureId, AcceptanceCriterionJson[] Criteria);
    private record AcceptanceCriterionJson(string Id, string Description, string Script, string Type, int TimeoutSeconds);
    
    // Test doubles for GitHub and Linear clients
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
            // Return deterministic offline responses based on prompt content
            if (userPrompt.Contains("Extract a reusable pattern"))
            {
                return Task.FromResult("{\"Category\":\"Correctness\",\"Slug\":\"null-guard\",\"Title\":\"Null Guard Pattern\",\"Problem\":\"Methods accept null inputs without validation, causing NullReferenceExceptions\",\"Solution\":\"Add null checks at method entry points and throw ArgumentNullException\",\"CodeExample\":\"public string Process(string input) { if (input == null) throw new ArgumentNullException(nameof(input)); return input.ToUpper(); }\",\"Tags\":[\"correctness\",\"null-safety\",\"defensive-programming\"]}");
            }
            if (userPrompt.Contains("Generate a regression test"))
            {
                return Task.FromResult("{\"TestPath\":\"tests/regression/NullGuardRegression.cs\",\"TestCode\":\"using Xunit;\\n\\npublic class NullGuardRegressionTests\\n{\\n    [Fact]\\n    public void Process_WithNullInput_ThrowsArgumentNullException()\\n    {\\n        // Arrange\\n        var example = new Example();\\n        \\n        // Act & Assert\\n        Assert.Throws<ArgumentNullException>(() => example.Process(null!));\\n    }\\n}\",\"Framework\":\"xUnit\"}");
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
}
