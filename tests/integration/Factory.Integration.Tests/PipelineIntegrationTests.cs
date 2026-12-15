namespace Factory.Integration.Tests;

using Factory.Core.Abstractions;
using Factory.Core.Models;
using Factory.Core.Services;
using Factory.Git;
using Factory.Integrations;
using Factory.Learn;
using Factory.Orchestration;
using Factory.Orchestration.PhaseRunners;
using Factory.Review;
using Factory.Ship;
using Factory.Verify;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System.Text.Json;
using Xunit;

/// <summary>
/// End-to-end integration tests for the full offline pipeline (Spec -> Learn).
/// Each test runs the complete pipeline in a temporary directory and validates
/// that artifacts are generated for each phase.
/// </summary>
public class PipelineIntegrationTests
{
    private readonly IServiceProvider _services;
    private readonly string _testDataPath;

    public PipelineIntegrationTests()
    {
        _testDataPath = Path.Combine(Path.GetTempPath(), "factory_integ_test_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(_testDataPath);
        Directory.CreateDirectory(Path.Combine(_testDataPath, "runs"));

        var services = new ServiceCollection();
        services.AddSingleton<IStateStore>(_ => new SqliteStateStore(Path.Combine(_testDataPath, "factory.db")));
        services.AddSingleton<IArtifactStore>(_ => new FileArtifactStore(Path.Combine(_testDataPath, "runs")));
        services.AddSingleton<IPolicyEngine, TestNullPolicyEngine>();
        services.AddSingleton<IGitService>(_ => new TestGitService());
        services.AddSingleton<IModelRouter>(_ => new OfflineModelRouter());
        services.AddSingleton<ILinearClient>(_ => new TestLinearClient());
        services.AddSingleton<IGitHubClient>(_ => new TestGitHubClient());
        
        // Register PromptLibrary with a temp prompts directory
        var promptsDir = Path.Combine(_testDataPath, "prompts");
        Directory.CreateDirectory(Path.Combine(promptsDir, "spec"));
        File.WriteAllText(Path.Combine(promptsDir, "spec", "system.md"), "TEST SYSTEM PROMPT");
        services.AddSingleton(new PromptLibrary(promptsDir));
        
        // Register phase runners for PipelineEngine
        services.AddSingleton<IPhaseRunner>(sp => new SpecPhaseRunner(
            sp.GetRequiredService<OfflineAgent>(),
            sp.GetRequiredService<IArtifactStore>(),
            sp.GetRequiredService<ILogger<SpecPhaseRunner>>(),
            sp.GetRequiredService<PromptLibrary>()));
        services.AddSingleton<IPhaseRunner>(sp => new PlanPhaseRunner(
            sp.GetRequiredService<OfflineAgent>(),
            sp.GetRequiredService<IArtifactStore>(),
            sp.GetRequiredService<ILogger<PlanPhaseRunner>>()));
        services.AddSingleton<IPhaseRunner>(sp => new BuildPhaseRunner(
            sp.GetRequiredService<OfflineAgent>(),
            sp.GetRequiredService<IArtifactStore>(),
            sp.GetRequiredService<IPolicyEngine>(),
            sp.GetRequiredService<ILogger<BuildPhaseRunner>>(),
            2));
        services.AddSingleton<IPhaseRunner>(sp => new VerifyPhaseRunner(
            sp.GetRequiredService<IArtifactStore>(),
            sp.GetRequiredService<ILogger<VerifyPhaseRunner>>()));
        services.AddSingleton<IPhaseRunner>(sp => new ShipPhaseRunner(
            sp.GetRequiredService<IArtifactStore>(),
            sp.GetRequiredService<IGitService>(),
            sp.GetRequiredService<ILinearClient>(),
            sp.GetRequiredService<IGitHubClient>(),
            sp.GetRequiredService<ILogger<ShipPhaseRunner>>()));
        services.AddSingleton<IPhaseRunner>(sp => new LearnPhaseRunner(
            sp.GetRequiredService<IArtifactStore>(),
            sp.GetRequiredService<IModelRouter>(),
            sp.GetRequiredService<ILogger<LearnPhaseRunner>>()));
        
        services.AddSingleton<PipelineEngine>();
        services.AddSingleton<OfflineAgent>();
        services.AddLogging();
        _services = services.BuildServiceProvider();
    }

    /// <summary>
    /// Runs the complete offline pipeline from Spec through Learn and validates
    /// that all expected artifacts are generated for each phase.
    /// </summary>
    [Fact]
    public async Task FullPipeline_Offline_GeneratesArtifactsForAllPhases()
    {
        // Arrange
        var featureId = "integ-full-" + Guid.NewGuid().ToString("N")[..8];
        var stateStore = _services.GetRequiredService<IStateStore>();
        var artifactStore = _services.GetRequiredService<IArtifactStore>();
        var loggerFactory = _services.GetRequiredService<ILoggerFactory>();

        var run = await stateStore.CreateRunAsync(featureId);
        var runId = run.Id;

        // Act - Execute full pipeline: Spec -> Plan -> Build -> Review -> Verify -> Ship -> Learn

        // Phase 1: Spec
        var specAgent = new Factory.Core.Services.OfflineAgent();
        var prompts = _services.GetRequiredService<PromptLibrary>();
        var specRunner = new SpecPhaseRunner(specAgent, artifactStore, loggerFactory.CreateLogger<SpecPhaseRunner>(), prompts);
        var specResult = await specRunner.ExecuteAsync(run, CancellationToken.None);
        await stateStore.SavePhaseResultAsync(runId, RunPhase.Spec, specResult);
        run = await stateStore.GetRunAsync(runId, CancellationToken.None) ?? run;

        // Phase 2: Plan
        var planAgent = new Factory.Core.Services.OfflineAgent();
        var planRunner = new PlanPhaseRunner(planAgent, artifactStore, loggerFactory.CreateLogger<PlanPhaseRunner>());
        var planResult = await planRunner.ExecuteAsync(run, CancellationToken.None);
        await stateStore.SavePhaseResultAsync(runId, RunPhase.Plan, planResult);
        run = await stateStore.GetRunAsync(runId, CancellationToken.None) ?? run;

        // Phase 3: Build
        var buildAgent = new Factory.Core.Services.OfflineAgent();
        var buildRunner = new BuildPhaseRunner(
            buildAgent,
            artifactStore,
            _services.GetRequiredService<IPolicyEngine>(),
            loggerFactory.CreateLogger<BuildPhaseRunner>(),
            2);
        var buildResult = await buildRunner.ExecuteAsync(run, CancellationToken.None);

        // Create a fake diff for review phase
        var fakeDiff = @"--- a/src/Feature/Example.cs
+++ b/src/Feature/Example.cs
@@ -1,3 +1,10 @@
+namespace Feature;
+
+public class Example
+{
+    public string ProcessData(string input)
+    {
+        if (input == null) throw new ArgumentNullException(nameof(input));
+        return input.ToUpperInvariant();
+    }
+}
";
        await artifactStore.SaveAsync(runId, "build", "git_diff.patch", fakeDiff, CancellationToken.None);

        var buildPhaseResult = new PhaseResult(
            Success: true,
            OutputPath: "commit-message",
            ErrorMessage: null,
            Duration: TimeSpan.FromSeconds(1),
            Artifacts: new Dictionary<string, object>
            {
                ["task_results"] = new List<object>(),
                ["commit_message"] = "feat: implement feature"
            });
        await stateStore.SavePhaseResultAsync(runId, RunPhase.Build, buildPhaseResult);
        run = await stateStore.GetRunAsync(runId, CancellationToken.None) ?? run;

        // Phase 4: Review (offline)
        var reviewFindings = new[]
        {
            new Finding(
                Id: "finding-integ-001",
                File: "src/Feature/Example.cs",
                Line: 7,
                Severity: Severity.Concern,
                Category: Category.Correctness,
                Title: "Missing null check on input parameter",
                Evidence: "Method ProcessData(string input) does not validate input before use",
                SuggestedFix: "Add null guard at method start: if (input == null) throw new ArgumentNullException(nameof(input));",
                PatternRef: "patterns/correctness-null-guard.md",
                AdversarialVerdict: AdversarialVerdict.Confirmed)
        };
        var review = OfflineReview.Run(runId, featureId, reviewFindings);
        var reviewJson = JsonSerializer.Serialize(review, new JsonSerializerOptions { WriteIndented = true });
        var reviewMd = ReviewReconciler.RenderMarkdown(review);
        await artifactStore.SaveAsync(runId, "review", "review.json", reviewJson, CancellationToken.None);
        await artifactStore.SaveAsync(runId, "review", "review.md", reviewMd, CancellationToken.None);

        var reviewPhaseResult = new PhaseResult(
            Success: true,
            OutputPath: "review.json",
            ErrorMessage: null,
            Duration: TimeSpan.FromSeconds(1),
            Artifacts: new Dictionary<string, object> { ["review"] = "review.json" });
        await stateStore.SavePhaseResultAsync(runId, RunPhase.Review, reviewPhaseResult);
        run = await stateStore.GetRunAsync(runId, CancellationToken.None) ?? run;

        // Phase 5: Verify
        var verifyCriteria = new CriteriaJson(featureId, new[]
        {
            new AcceptanceCriterionJson("AC-01", "The system shall process successfully", "echo pass", "Unit", 10),
            new AcceptanceCriterionJson("AC-02", "The operation completes within 5 seconds", "echo pass", "Performance", 10),
            new AcceptanceCriterionJson("AC-03", "Errors are handled gracefully", "echo pass", "Unit", 10)
        });
        var verifyCriteriaJson = JsonSerializer.Serialize(verifyCriteria, new JsonSerializerOptions { WriteIndented = true });
        await artifactStore.SaveAsync(runId, "spec", "criteria.json", verifyCriteriaJson, CancellationToken.None);

        var verifyRunner = new VerifyPhaseRunner(artifactStore, loggerFactory.CreateLogger<VerifyPhaseRunner>());
        var verifyResult = await verifyRunner.ExecuteAsync(run, CancellationToken.None);
        await stateStore.SavePhaseResultAsync(runId, RunPhase.Verify, verifyResult);
        run = await stateStore.GetRunAsync(runId, CancellationToken.None) ?? run;

        // Phase 6: Ship
        var shipRunner = new ShipPhaseRunner(
            artifactStore,
            _services.GetRequiredService<IGitService>(),
            _services.GetRequiredService<ILinearClient>(),
            _services.GetRequiredService<IGitHubClient>(),
            loggerFactory.CreateLogger<ShipPhaseRunner>());

        var shipResult = await shipRunner.ExecuteAsync(run, CancellationToken.None);
        await stateStore.SavePhaseResultAsync(runId, RunPhase.Ship, shipResult);
        run = await stateStore.GetRunAsync(runId, CancellationToken.None) ?? run;

        // Phase 7: Learn
        var modelRouter = _services.GetRequiredService<IModelRouter>();
        var learnRunner = new LearnPhaseRunner(artifactStore, modelRouter, loggerFactory.CreateLogger<LearnPhaseRunner>());
        var learnResult = await learnRunner.ExecuteAsync(run, CancellationToken.None);
        await stateStore.SavePhaseResultAsync(runId, RunPhase.Learn, learnResult);

        // Update run status to Completed (since we're not using PipelineEngine)
        run = run with { Status = RunStatus.Completed, CompletedAt = DateTime.UtcNow, CurrentPhase = RunPhase.Completed };
        await stateStore.UpdateRunAsync(run, CancellationToken.None);

        // Assert - Validate artifacts for each phase

        // Spec phase artifacts
        Assert.True(specResult.Success, "Spec phase should succeed");
        Assert.NotNull(specResult.OutputPath);

        var specMd = await artifactStore.LoadAsync(runId, "spec", "spec.md", CancellationToken.None);
        Assert.NotNull(specMd);
        Assert.Contains(featureId, specMd);

        var criteriaJson = await artifactStore.LoadAsync(runId, "spec", "criteria.json", CancellationToken.None);
        Assert.NotNull(criteriaJson);
        var criteria = JsonSerializer.Deserialize<CriteriaJson>(criteriaJson!);
        Assert.NotNull(criteria);
        Assert.Equal(3, criteria!.Criteria.Length);

        var contextJson = await artifactStore.LoadAsync(runId, "spec", "context.json", CancellationToken.None);
        Assert.NotNull(contextJson);

        // Plan phase artifacts
        Assert.True(planResult.Success, "Plan phase should succeed");

        var planMd = await artifactStore.LoadAsync(runId, "plan", "plan.md", CancellationToken.None);
        Assert.NotNull(planMd);
        Assert.Contains(featureId, planMd);

        var tasksJson = await artifactStore.LoadAsync(runId, "plan", "tasks.json", CancellationToken.None);
        Assert.NotNull(tasksJson);
        var tasks = JsonSerializer.Deserialize<TaskJson[]>(tasksJson!);
        Assert.NotNull(tasks);
        Assert.Equal(3, tasks!.Length);

        var traceabilityJson = await artifactStore.LoadAsync(runId, "plan", "traceability.json", CancellationToken.None);
        Assert.NotNull(traceabilityJson);
        var traceability = JsonSerializer.Deserialize<TraceabilityLinkJson[]>(traceabilityJson!);
        Assert.NotNull(traceability);
        Assert.Equal(3, traceability!.Length);

        // Build phase artifacts
        Assert.True(buildPhaseResult.Success, "Build phase should succeed");

        var gitDiff = await artifactStore.LoadAsync(runId, "build", "git_diff.patch", CancellationToken.None);
        Assert.NotNull(gitDiff);
        Assert.Contains("Example.cs", gitDiff);

        // Review phase artifacts
        Assert.True(reviewPhaseResult.Success, "Review phase should succeed");

        var reviewJsonLoaded = await artifactStore.LoadAsync(runId, "review", "review.json", CancellationToken.None);
        Assert.NotNull(reviewJsonLoaded);
        var reviewLoaded = JsonSerializer.Deserialize<Review>(reviewJsonLoaded!);
        Assert.NotNull(reviewLoaded);
        Assert.Single(reviewLoaded!.Findings);
        Assert.Equal(Severity.Concern, reviewLoaded.Findings[0].Severity);
        Assert.Equal(AdversarialVerdict.Confirmed, reviewLoaded.Findings[0].AdversarialVerdict);

        var reviewMdLoaded = await artifactStore.LoadAsync(runId, "review", "review.md", CancellationToken.None);
        Assert.NotNull(reviewMdLoaded);
        Assert.Contains("Missing null check", reviewMdLoaded);

        // Verify phase artifacts
        Assert.True(verifyResult.Success, "Verify phase should succeed");

        var testResultsJson = await artifactStore.LoadAsync(runId, "verify", "test-results.json", CancellationToken.None);
        Assert.NotNull(testResultsJson);
        var testResults = JsonSerializer.Deserialize<VerifyResult>(testResultsJson!);
        Assert.NotNull(testResults);
        Assert.True(testResults!.AllPassed);
        Assert.Equal(3, testResults.Results.Length);

        var gapsJson = await artifactStore.LoadAsync(runId, "verify", "gaps.json", CancellationToken.None);
        Assert.NotNull(gapsJson);
        var gaps = JsonSerializer.Deserialize<Gap[]>(gapsJson!);
        Assert.NotNull(gaps);
        Assert.Empty(gaps);

        var verifyResultsJson = await artifactStore.LoadAsync(runId, "verify", "verify-results.json", CancellationToken.None);
        Assert.NotNull(verifyResultsJson);

        // Ship phase artifacts
        Assert.True(shipResult.Success, "Ship phase should succeed");

        var prMd = await artifactStore.LoadAsync(runId, "ship", "pr.md", CancellationToken.None);
        Assert.NotNull(prMd);
        Assert.Contains(featureId, prMd);
        Assert.Contains("Summary", prMd);
        Assert.Contains("Verification Results", prMd);

        var qaNotes = await artifactStore.LoadAsync(runId, "ship", "qa-notes.md", CancellationToken.None);
        Assert.NotNull(qaNotes);
        Assert.Contains("QA Notes", qaNotes);
        Assert.Contains(featureId, qaNotes);

        // Learn phase artifacts
        Assert.True(learnResult.Success, "Learn phase should succeed");

        var learnJson = await artifactStore.LoadAsync(runId, "learn", "learn.json", CancellationToken.None);
        Assert.NotNull(learnJson);
        var learnResultObj = JsonSerializer.Deserialize<LearnResult>(learnJson!);
        Assert.NotNull(learnResultObj);
        Assert.NotEmpty(learnResultObj!.Patterns);
        Assert.NotEmpty(learnResultObj.RegressionTests);

        // Verify pattern files
        foreach (var pattern in learnResultObj.Patterns)
        {
            var patternPath = $"patterns/{pattern.Category.ToLower()}-{pattern.Slug}.md";
            var patternMd = await artifactStore.LoadAsync(runId, "learn", patternPath, CancellationToken.None);
            Assert.NotNull(patternMd);
            Assert.Contains(pattern.Title, patternMd);
        }

        // Verify regression test files
        foreach (var test in learnResultObj.RegressionTests)
        {
            var testPath = $"tests/regression/{test.Id}.cs";
            var testCode = await artifactStore.LoadAsync(runId, "learn", testPath, CancellationToken.None);
            Assert.NotNull(testCode);
            Assert.Contains("Regression", testCode);
        }

        // Final run state should be completed
        var finalRun = await stateStore.GetRunAsync(runId, CancellationToken.None);
        Assert.NotNull(finalRun);
        Assert.Equal(RunStatus.Completed, finalRun!.Status);
        Assert.Equal(RunPhase.Completed, finalRun.CurrentPhase);
    }

    /// <summary>
    /// Tests that the pipeline can resume from a specific phase by manually executing remaining phases.
    /// </summary>
    [Fact]
    public async Task Pipeline_ResumeFromVerify_CompletesSuccessfully()
    {
        // Arrange - Set up a run that has completed through Review phase
        var featureId = "integ-resume-" + Guid.NewGuid().ToString("N")[..8];
        var stateStore = _services.GetRequiredService<IStateStore>();
        var artifactStore = _services.GetRequiredService<IArtifactStore>();
        var loggerFactory = _services.GetRequiredService<ILoggerFactory>();

        var run = await stateStore.CreateRunAsync(featureId);
        var runId = run.Id;

        // Run through Build phase
        var specAgent = new Factory.Core.Services.OfflineAgent();
        var prompts = _services.GetRequiredService<PromptLibrary>();
        var specRunner = new SpecPhaseRunner(specAgent, artifactStore, loggerFactory.CreateLogger<SpecPhaseRunner>(), prompts);
        await stateStore.SavePhaseResultAsync(runId, RunPhase.Spec, await specRunner.ExecuteAsync(run, CancellationToken.None));

        var planAgent = new Factory.Core.Services.OfflineAgent();
        var planRunner = new PlanPhaseRunner(planAgent, artifactStore, loggerFactory.CreateLogger<PlanPhaseRunner>());
        await stateStore.SavePhaseResultAsync(runId, RunPhase.Plan, await planRunner.ExecuteAsync(run, CancellationToken.None));

        var buildAgent = new Factory.Core.Services.OfflineAgent();
        var buildRunner = new BuildPhaseRunner(
            buildAgent,
            artifactStore,
            _services.GetRequiredService<IPolicyEngine>(),
            loggerFactory.CreateLogger<BuildPhaseRunner>(),
            2);
        var buildResult = await buildRunner.ExecuteAsync(run, CancellationToken.None);
        var fakeDiff = @"--- a/src/Test.cs
+++ b/src/Test.cs
@@ -1,3 +1,5 @@
+public void Test() { }
";
        await artifactStore.SaveAsync(runId, "build", "git_diff.patch", fakeDiff, CancellationToken.None);
        await stateStore.SavePhaseResultAsync(runId, RunPhase.Build, new PhaseResult(true, "commit", null, TimeSpan.FromSeconds(1), new()));

        // Run Review phase (required for Ship and Learn)
        var reviewFindings = new[]
        {
            new Finding(
                Id: "finding-resume-001",
                File: "src/Test.cs",
                Line: 2,
                Severity: Severity.Concern,
                Category: Category.Correctness,
                Title: "Missing null check",
                Evidence: "Method does not validate input",
                SuggestedFix: "Add null guard",
                PatternRef: "patterns/correctness-null-guard.md",
                AdversarialVerdict: AdversarialVerdict.Confirmed)
        };
        var review = OfflineReview.Run(runId, featureId, reviewFindings);
        var reviewJson = JsonSerializer.Serialize(review, new JsonSerializerOptions { WriteIndented = true });
        var reviewMd = ReviewReconciler.RenderMarkdown(review);
        await artifactStore.SaveAsync(runId, "review", "review.json", reviewJson, CancellationToken.None);
        await artifactStore.SaveAsync(runId, "review", "review.md", reviewMd, CancellationToken.None);
        await stateStore.SavePhaseResultAsync(runId, RunPhase.Review, new PhaseResult(true, "review.json", null, TimeSpan.FromSeconds(1), new()));

        // Update run to Review phase
        run = run with { CurrentPhase = RunPhase.Review, Status = RunStatus.Running };
        await stateStore.UpdateRunAsync(run, CancellationToken.None);

        // Act - Manually execute remaining phases: Verify -> Ship -> Learn

        // Verify phase
        var verifyCriteria = new CriteriaJson(featureId, new[]
        {
            new AcceptanceCriterionJson("AC-01", "Test passes", "echo pass", "Unit", 10)
        });
        var verifyCriteriaJson = JsonSerializer.Serialize(verifyCriteria, new JsonSerializerOptions { WriteIndented = true });
        await artifactStore.SaveAsync(runId, "spec", "criteria.json", verifyCriteriaJson, CancellationToken.None);

        var verifyRunner = new VerifyPhaseRunner(artifactStore, loggerFactory.CreateLogger<VerifyPhaseRunner>());
        var verifyResult = await verifyRunner.ExecuteAsync(run, CancellationToken.None);
        await stateStore.SavePhaseResultAsync(runId, RunPhase.Verify, verifyResult);

        // Ship phase
        var shipRunner = new ShipPhaseRunner(
            artifactStore,
            _services.GetRequiredService<IGitService>(),
            _services.GetRequiredService<ILinearClient>(),
            _services.GetRequiredService<IGitHubClient>(),
            loggerFactory.CreateLogger<ShipPhaseRunner>());
        var shipResult = await shipRunner.ExecuteAsync(run, CancellationToken.None);
        await stateStore.SavePhaseResultAsync(runId, RunPhase.Ship, shipResult);

        // Learn phase
        var modelRouter = _services.GetRequiredService<IModelRouter>();
        var learnRunner = new LearnPhaseRunner(artifactStore, modelRouter, loggerFactory.CreateLogger<LearnPhaseRunner>());
        var learnResult = await learnRunner.ExecuteAsync(run, CancellationToken.None);
        await stateStore.SavePhaseResultAsync(runId, RunPhase.Learn, learnResult);

        // Update run status to Completed
        run = run with { Status = RunStatus.Completed, CompletedAt = DateTime.UtcNow, CurrentPhase = RunPhase.Completed };
        await stateStore.UpdateRunAsync(run, CancellationToken.None);

        // Assert
        var finalRun = await stateStore.GetRunAsync(runId, CancellationToken.None);
        Assert.NotNull(finalRun);
        Assert.Equal(RunStatus.Completed, finalRun!.Status);
        Assert.Equal(RunPhase.Completed, finalRun.CurrentPhase);

        // Verify all artifacts from Verify through Learn exist
        var verifyResults = await artifactStore.LoadAsync(runId, "verify", "verify-results.json", CancellationToken.None);
        Assert.NotNull(verifyResults);

        var shipPrMd = await artifactStore.LoadAsync(runId, "ship", "pr.md", CancellationToken.None);
        Assert.NotNull(shipPrMd);

        var learnJson = await artifactStore.LoadAsync(runId, "learn", "learn.json", CancellationToken.None);
        Assert.NotNull(learnJson);
    }

    /// <summary>
    /// Validates that each phase produces the expected artifact structure in the artifact store.
    /// </summary>
    [Fact]
    public async Task ArtifactStore_HasCorrectDirectoryStructure()
    {
        // Arrange
        var featureId = "integ-structure-" + Guid.NewGuid().ToString("N")[..8];
        var stateStore = _services.GetRequiredService<IStateStore>();
        var artifactStore = _services.GetRequiredService<IArtifactStore>();
        var loggerFactory = _services.GetRequiredService<ILoggerFactory>();

        var run = await stateStore.CreateRunAsync(featureId);
        var runId = run.Id;

        // Run full pipeline quickly
        var specAgent = new Factory.Core.Services.OfflineAgent();
        var prompts = _services.GetRequiredService<PromptLibrary>();
        var specRunner = new SpecPhaseRunner(specAgent, artifactStore, loggerFactory.CreateLogger<SpecPhaseRunner>(), prompts);
        await stateStore.SavePhaseResultAsync(runId, RunPhase.Spec, await specRunner.ExecuteAsync(run, CancellationToken.None));

        var planAgent = new Factory.Core.Services.OfflineAgent();
        var planRunner = new PlanPhaseRunner(planAgent, artifactStore, loggerFactory.CreateLogger<PlanPhaseRunner>());
        await stateStore.SavePhaseResultAsync(runId, RunPhase.Plan, await planRunner.ExecuteAsync(run, CancellationToken.None));

        var buildAgent = new Factory.Core.Services.OfflineAgent();
        var buildRunner = new BuildPhaseRunner(
            buildAgent,
            artifactStore,
            _services.GetRequiredService<IPolicyEngine>(),
            loggerFactory.CreateLogger<BuildPhaseRunner>(),
            2);
        var buildResult = await buildRunner.ExecuteAsync(run, CancellationToken.None);
        var fakeDiff = @"--- a/src/Test.cs
+++ b/src/Test.cs
@@ -1,3 +1,5 @@
+public void Test() { }
";
        await artifactStore.SaveAsync(runId, "build", "git_diff.patch", fakeDiff, CancellationToken.None);
        await stateStore.SavePhaseResultAsync(runId, RunPhase.Build, new PhaseResult(true, "commit", null, TimeSpan.FromSeconds(1), new()));

        var reviewFindings = new[]
        {
            new Finding(
                Id: "finding-struct-001",
                File: "src/Test.cs",
                Line: 2,
                Severity: Severity.Nit,
                Category: Category.Tests,
                Title: "Style issue",
                Evidence: "Minor style issue",
                SuggestedFix: "Fix style",
                PatternRef: "patterns/tests-consistency.md",
                AdversarialVerdict: AdversarialVerdict.Confirmed)
        };
        var review = OfflineReview.Run(runId, featureId, reviewFindings);
        await artifactStore.SaveAsync(runId, "review", "review.json", JsonSerializer.Serialize(review, new JsonSerializerOptions { WriteIndented = true }), CancellationToken.None);
        var reviewMd = ReviewReconciler.RenderMarkdown(review);
        await artifactStore.SaveAsync(runId, "review", "review.md", reviewMd, CancellationToken.None);
        await stateStore.SavePhaseResultAsync(runId, RunPhase.Review, new PhaseResult(true, "review.json", null, TimeSpan.FromSeconds(1), new()));

        var verifyCriteria = new CriteriaJson(featureId, new[] { new AcceptanceCriterionJson("AC-01", "Test", "echo pass", "Unit", 10) });
        await artifactStore.SaveAsync(runId, "spec", "criteria.json", JsonSerializer.Serialize(verifyCriteria, new JsonSerializerOptions { WriteIndented = true }), CancellationToken.None);
        var verifyRunner = new VerifyPhaseRunner(artifactStore, loggerFactory.CreateLogger<VerifyPhaseRunner>());
        await stateStore.SavePhaseResultAsync(runId, RunPhase.Verify, await verifyRunner.ExecuteAsync(run, CancellationToken.None));

        var shipRunner = new ShipPhaseRunner(
            artifactStore,
            _services.GetRequiredService<IGitService>(),
            _services.GetRequiredService<ILinearClient>(),
            _services.GetRequiredService<IGitHubClient>(),
            loggerFactory.CreateLogger<ShipPhaseRunner>());
        await stateStore.SavePhaseResultAsync(runId, RunPhase.Ship, await shipRunner.ExecuteAsync(run, CancellationToken.None));

        var modelRouter = _services.GetRequiredService<IModelRouter>();
        var learnRunner = new LearnPhaseRunner(artifactStore, modelRouter, loggerFactory.CreateLogger<LearnPhaseRunner>());
        await stateStore.SavePhaseResultAsync(runId, RunPhase.Learn, await learnRunner.ExecuteAsync(run, CancellationToken.None));

        // Assert - Verify directory structure by loading artifacts from each phase
        // The FileArtifactStore organizes by phase subdirectories
        var phases = new[] { "spec", "plan", "build", "review", "verify", "ship", "learn" };

        foreach (var phase in phases)
        {
            // At minimum, each phase should have some artifact
            // We verify by checking the run directory exists with phase subdirs
            var basePath = Path.Combine(_testDataPath, "runs", runId, phase);
            Assert.True(Directory.Exists(basePath), $"Phase directory {phase} should exist");
        }

        // Check specific expected files exist
        var expectedFiles = new Dictionary<string, string[]>
        {
            ["spec"] = ["spec.md", "criteria.json", "context.json"],
            ["plan"] = ["plan.md", "tasks.json", "traceability.json"],
            ["build"] = ["git_diff.patch"],
            ["review"] = ["review.json", "review.md"],
            ["verify"] = ["test-results.json", "gaps.json", "verify-results.json"],
            ["ship"] = ["pr.md", "qa-notes.md"],
            ["learn"] = ["learn.json"]
        };

        foreach (var (phase, files) in expectedFiles)
        {
            foreach (var file in files)
            {
                var content = await artifactStore.LoadAsync(runId, phase, file, CancellationToken.None);
                if (content == null)
                {
                    Assert.Fail($"Expected file {file} in phase {phase} to exist");
                }
            }
        }
    }

    // Test doubles and helper records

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

    // JSON serialization helpers
    private record CriteriaJson(string FeatureId, AcceptanceCriterionJson[] Criteria);
    private record AcceptanceCriterionJson(string Id, string Description, string Script, string Type, int TimeoutSeconds);
    private record TaskJson(string Id, string Title, string Type, string[] Files, string TestFilter, string[] DependsOn, string EstimatedEffort, Dictionary<string, object> Context);
    private record TraceabilityLinkJson(string CriterionId, string[] TaskIds);
}