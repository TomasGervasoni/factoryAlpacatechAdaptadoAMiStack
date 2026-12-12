namespace Factory.CLI.Commands;

using System.ComponentModel;

using Factory.Core.Abstractions;
using Factory.Core.Models;
using Factory.Core.Services;
using Factory.Learn;
using Factory.Orchestration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Spectre.Console;
using Spectre.Console.Cli;
using System.Text.Json;

public sealed class LearnSettings : BaseSettings
{
    [CommandArgument(0, "<FEATURE_ID>")]
    [Description("Feature ID")]
    public string FeatureId { get; set; } = "";
}

public sealed class LearnCommand : BaseCommand<LearnSettings>
{
    public LearnCommand() : base() { }

    public override int Execute(CommandContext context, LearnSettings settings)
    {
        var logger = _services.GetRequiredService<ILogger<LearnCommand>>();

        try
        {
            AnsiConsole.MarkupLine($"[bold blue]Running Learn phase for {settings.FeatureId}[/]");
            AnsiConsole.MarkupLine($"Offline mode: {settings.Offline}");

            using var scope = _services.CreateScope();
            var stateStore = scope.ServiceProvider.GetRequiredService<IStateStore>();
            var artifactStore = scope.ServiceProvider.GetRequiredService<IArtifactStore>();
            var modelRouter = scope.ServiceProvider.GetService<IModelRouter>();
            var loggerFactory = scope.ServiceProvider.GetRequiredService<ILoggerFactory>();

            // Find the latest run for this feature
            var runs = stateStore.GetRunsAsync(settings.FeatureId).GetAwaiter().GetResult();
            var run = runs.FirstOrDefault(r => r.Status == RunStatus.Completed || r.Status == RunStatus.Running);
            
            if (run == null)
            {
                AnsiConsole.MarkupLine($"[red]✗[/] No run found for feature {settings.FeatureId}. Run all previous phases first.");
                return 1;
            }

            // Check if ship phase completed
            var shipResult = stateStore.GetPhaseResultAsync(run.Id, RunPhase.Ship).GetAwaiter().GetResult();
            if (shipResult == null || !shipResult.Success)
            {
                AnsiConsole.MarkupLine($"[red]✗[/] Ship phase not completed for run {run.Id}. Run 'ship' first.");
                return 1;
            }

            LearnResult learnResult;

            if (settings.Offline || modelRouter == null)
            {
                // Offline mode: generate deterministic learn artifacts
                learnResult = GenerateOfflineLearnArtifacts(run, artifactStore);
            }
            else
            {
                // Online mode: use LearnPhaseRunner with model calls
                var learnRunner = new LearnPhaseRunner(
                    artifactStore,
                    modelRouter,
                    loggerFactory.CreateLogger<LearnPhaseRunner>());

                var runnerResult = learnRunner.ExecuteAsync(run, CancellationToken.None).GetAwaiter().GetResult();

                if (!runnerResult.Success)
                {
                    AnsiConsole.MarkupLine($"[red]✗[/] Learn phase failed: {runnerResult.ErrorMessage}");
                    return 1;
                }

                var loadedLearnJson = artifactStore.LoadAsync(run.Id, "learn", "learn.json", CancellationToken.None).GetAwaiter().GetResult();
                learnResult = JsonSerializer.Deserialize<LearnResult>(loadedLearnJson!)!;
            }

            // Save learn artifacts
            var serializedLearnJson = JsonSerializer.Serialize(learnResult, new JsonSerializerOptions { WriteIndented = true });
            var learnJsonPath = artifactStore.SaveAsync(run.Id, "learn", "learn.json", serializedLearnJson, CancellationToken.None).GetAwaiter().GetResult();

            // Save individual pattern and regression test files
            foreach (var pattern in learnResult.Patterns)
            {
                var patternPath = $"patterns/{pattern.Category.ToLower()}-{pattern.Slug}.md";
                var patternMd = GeneratePatternMarkdown(pattern);
                artifactStore.SaveAsync(run.Id, "learn", patternPath, patternMd, CancellationToken.None).GetAwaiter().GetResult();
            }

            foreach (var test in learnResult.RegressionTests)
            {
                var testPath = $"tests/regression/{test.Id}.cs";
                artifactStore.SaveAsync(run.Id, "learn", testPath, test.TestCode, CancellationToken.None).GetAwaiter().GetResult();
            }

            run = run with { CurrentPhase = RunPhase.Learn, LearnPath = learnJsonPath };
            stateStore.UpdateRunAsync(run).GetAwaiter().GetResult();

            var phaseResult = new PhaseResult(
                Success: true,
                OutputPath: learnJsonPath,
                ErrorMessage: null,
                Duration: TimeSpan.Zero,
                Artifacts: new Dictionary<string, object>
                {
                    ["learn"] = learnJsonPath,
                    ["patterns"] = learnResult.Patterns.Length,
                    ["regression_tests"] = learnResult.RegressionTests.Length,
                    ["agents_md_updates"] = learnResult.AgentsMdUpdates.Length
                });
            stateStore.SavePhaseResultAsync(run.Id, RunPhase.Learn, phaseResult).GetAwaiter().GetResult();

            // Copy to docs
            var artifactsToCopy = new List<string> { "learn.json" };
            artifactsToCopy.AddRange(learnResult.Patterns.Select(p => $"patterns/{p.Category.ToLower()}-{p.Slug}.md"));
            artifactsToCopy.AddRange(learnResult.RegressionTests.Select(t => $"tests/regression/{t.Id}.cs"));
            CopyArtifactsToDocs(settings.FeatureId, artifactStore, run.Id, "learn", artifactsToCopy.ToArray());

            AnsiConsole.MarkupLine($"[green]✓[/] Learn phase completed successfully");
            AnsiConsole.MarkupLine($"  Patterns extracted: {learnResult.Patterns.Length}");
            AnsiConsole.MarkupLine($"  Regression tests generated: {learnResult.RegressionTests.Length}");
            AnsiConsole.MarkupLine($"  AGENTS.md updates: {learnResult.AgentsMdUpdates.Length}");

            // Mark run as completed
            run = run with { Status = RunStatus.Completed, CompletedAt = DateTime.UtcNow, CurrentPhase = RunPhase.Completed };
            stateStore.UpdateRunAsync(run).GetAwaiter().GetResult();

            return 0;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Learn command failed");
            AnsiConsole.MarkupLine($"[red]✗[/] Learn command failed: {ex.Message}");
            return 1;
        }
    }

    private LearnResult GenerateOfflineLearnArtifacts(Run run, IArtifactStore artifactStore)
    {
        var reviewContent = artifactStore.LoadAsync(run.Id, "review", "review.json", CancellationToken.None).GetAwaiter().GetResult();
        var diff = artifactStore.LoadAsync(run.Id, "build", "git_diff.patch", CancellationToken.None).GetAwaiter().GetResult() ?? "";

        if (reviewContent == null)
            throw new InvalidOperationException("Review not found. Run Review phase first.");

        var review = JsonSerializer.Deserialize<Review>(reviewContent)!;

        var blockersAndConcerns = review.Findings
            .Where(f => f.Severity == Severity.Blocker || f.Severity == Severity.Concern)
            .Where(f => f.AdversarialVerdict == AdversarialVerdict.Confirmed)
            .ToArray();

        var patterns = new List<Pattern>();
        var regressionTests = new List<RegressionTest>();

        foreach (var finding in blockersAndConcerns)
        {
            var pattern = ExtractPatternOffline(finding, diff);
            if (pattern != null) patterns.Add(pattern);

            var regressionTest = GenerateRegressionTestOffline(finding, diff);
            if (regressionTest != null) regressionTests.Add(regressionTest);
        }

        return new LearnResult(
            RunId: run.Id,
            FeatureId: run.FeatureId,
            Patterns: patterns.ToArray(),
            RegressionTests: regressionTests.ToArray(),
            AgentsMdUpdates: [],
            CompletedAt: DateTime.UtcNow);
    }

    private Pattern? ExtractPatternOffline(Finding finding, string diff)
    {
        var category = finding.Category.ToString();
        var slug = finding.Id.Replace("finding-", "").Replace("-", "");

        return new Pattern(
            Id: $"pattern-{category.ToLower()}-{slug}",
            Category: category,
            Slug: slug,
            Title: $"Prevent {finding.Title}",
            Problem: finding.Evidence,
            Solution: finding.SuggestedFix,
            CodeExample: $"// Example fix for {finding.Title}\n// {finding.SuggestedFix}",
            Tags: new[] { category.ToLower(), "offline", "auto-generated" },
            CreatedAt: DateTime.UtcNow);
    }

    private RegressionTest? GenerateRegressionTestOffline(Finding finding, string diff)
    {
        return new RegressionTest(
            Id: $"regression-{finding.Id}",
            FindingId: finding.Id,
            TestPath: $"tests/Regression/{finding.Id}Tests.cs",
            TestCode: $$"""
            using Xunit;

            namespace Tests.Regression;

            /// <summary>
            /// Regression test for: {{finding.Title}}
            /// Finding ID: {{finding.Id}}
            /// File: {{finding.File}}:{{finding.Line}}
            /// </summary>
            public class {{finding.Id.Replace("-", "_")}}Tests
            {
                [Fact]
                public void Should_{{finding.Title.Replace(" ", "_").Replace(":", "")}}()
                {
                    // Arrange
                    // TODO: Set up test scenario based on finding evidence
                    // {{finding.Evidence}}

                    // Act
                    // TODO: Execute the code that triggered the finding

                    // Assert
                    // TODO: Verify the fix prevents the issue
                    // {{finding.SuggestedFix}}
                    
                    Assert.True(true, "Regression test placeholder - implement based on finding");
                }
            }
            """,
            Framework: "xUnit");
    }

    private string GeneratePatternMarkdown(Pattern pattern)
    {
        return $@"# {pattern.Title}

**Category**: {pattern.Category}  
**Slug**: {pattern.Slug}  
**Created**: {pattern.CreatedAt:yyyy-MM-dd}  
**Tags**: {string.Join(", ", pattern.Tags)}

## Problem
{pattern.Problem}

## Solution
{pattern.Solution}

## Code Example
```csharp
{pattern.CodeExample}
```
";
    }

    private void CopyArtifactsToDocs(string featureId, IArtifactStore artifactStore, string runId, string phase, string[] artifacts)
    {
        var docsPath = Path.Combine(AppContext.BaseDirectory, "docs", "factory", featureId);
        Directory.CreateDirectory(docsPath);

        foreach (var artifact in artifacts)
        {
            var content = artifactStore.LoadAsync(runId, phase, artifact, CancellationToken.None).GetAwaiter().GetResult();
            if (content != null)
            {
                var destPath = Path.Combine(docsPath, artifact);
                Directory.CreateDirectory(Path.GetDirectoryName(destPath)!);
                File.WriteAllText(destPath, content);
            }
        }
    }
}



