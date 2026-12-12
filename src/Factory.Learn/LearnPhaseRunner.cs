namespace Factory.Learn;

using Factory.Core.Abstractions;
using Factory.Core.Models;
using Factory.Core.Services;
using Factory.Orchestration;
using Microsoft.Extensions.Logging;
using System.Text.Json;

public class LearnPhaseRunner : IPhaseRunner
{
    private readonly IArtifactStore _artifactStore;
    private readonly IModelRouter _modelRouter;
    private readonly ILogger<LearnPhaseRunner> _logger;

    public RunPhase Phase => RunPhase.Learn;

    public LearnPhaseRunner(IArtifactStore artifactStore, IModelRouter modelRouter, ILogger<LearnPhaseRunner> logger)
    {
        _artifactStore = artifactStore;
        _modelRouter = modelRouter;
        _logger = logger;
    }

    public async Task<PhaseResult> ExecuteAsync(Run run, CancellationToken ct)
    {
        var startTime = DateTime.UtcNow;

        try
        {
            var reviewContent = await _artifactStore.LoadAsync(run.Id, "review", "review.json", ct);
            var verifyContent = await _artifactStore.LoadAsync(run.Id, "verify", "verify-results.json", ct);
            var diff = await _artifactStore.LoadAsync(run.Id, "build", "git_diff.patch", ct);

            if (reviewContent == null)
                throw new InvalidOperationException("Review not found. Run Review phase first.");

            var review = JsonSerializer.Deserialize<Review>(reviewContent)!;

            var blockersAndConcerns = review.Findings
                .Where(f => f.Severity == Severity.Blocker || f.Severity == Severity.Concern)
                .Where(f => f.AdversarialVerdict == AdversarialVerdict.Confirmed)
                .ToArray();

            var patterns = new List<Pattern>();
            var regressionTests = new List<RegressionTest>();
            var agentsMdUpdates = new List<AgentsMdUpdate>();

            foreach (var finding in blockersAndConcerns)
            {
                var pattern = await ExtractPatternAsync(finding, diff ?? "", ct);
                if (pattern != null) patterns.Add(pattern);

                var regressionTest = await GenerateRegressionTestAsync(finding, diff ?? "", ct);
                if (regressionTest != null) regressionTests.Add(regressionTest);
            }

            var agentsUpdate = await GenerateAgentsMdUpdateAsync(patterns, ct);
            if (agentsUpdate != null) agentsMdUpdates.Add(agentsUpdate);

            var learnResult = new LearnResult(
                RunId: run.Id,
                FeatureId: run.FeatureId,
                Patterns: patterns.ToArray(),
                RegressionTests: regressionTests.ToArray(),
                AgentsMdUpdates: agentsMdUpdates.ToArray(),
                CompletedAt: DateTime.UtcNow
            );

            var learnPath = await _artifactStore.SaveAsync(run.Id, "learn", "learn.json", JsonSerializer.Serialize(learnResult, new JsonSerializerOptions { WriteIndented = true }), ct);

            foreach (var pattern in patterns)
            {
                var patternPath = $"patterns/{pattern.Category.ToLower()}-{pattern.Slug}.md";
                await _artifactStore.SaveAsync(run.Id, "learn", patternPath, GeneratePatternMarkdown(pattern), ct);
            }

            foreach (var test in regressionTests)
            {
                var testPath = $"tests/regression/{test.Id}.cs";
                await _artifactStore.SaveAsync(run.Id, "learn", testPath, test.TestCode, ct);
            }

            return new PhaseResult(
                Success: true,
                OutputPath: learnPath,
                ErrorMessage: null,
                Duration: DateTime.UtcNow - startTime,
                Artifacts: new Dictionary<string, object>
                {
                    ["patterns"] = patterns.Count,
                    ["regression_tests"] = regressionTests.Count,
                    ["agents_md_updates"] = agentsMdUpdates.Count
                }
            );
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Learn phase failed for run {RunId}", run.Id);
            return new PhaseResult(
                Success: false,
                OutputPath: null,
                ErrorMessage: ex.Message,
                Duration: DateTime.UtcNow - startTime,
                Artifacts: new Dictionary<string, object>()
            );
        }
    }

    private async Task<Pattern?> ExtractPatternAsync(Finding finding, string diff, CancellationToken ct)
    {
        var prompt = $@"Extract a reusable pattern from this finding to prevent recurrence.

Finding:
- Category: {finding.Category}
- Title: {finding.Title}
- Evidence: {finding.Evidence}
- Suggested Fix: {finding.SuggestedFix}

Diff context:
{diff[..Math.Min(3000, diff.Length)]}

Output JSON with: category, slug, title, problem, solution, code_example, tags";

        try
        {
            var response = await _modelRouter.CompleteAsync("nemotron", "You are a Principal Engineer documenting patterns for organizational learning.", prompt, ct);
            var jsonStart = response.IndexOf('{');
            var jsonEnd = response.LastIndexOf('}') + 1;
            if (jsonStart >= 0 && jsonEnd > jsonStart)
            {
                var json = response.Substring(jsonStart, jsonEnd - jsonStart);
                var patternData = JsonSerializer.Deserialize<PatternData>(json);
                if (patternData != null)
                {
                    return new Pattern(
                        Id: $"pattern-{finding.Category.ToString().ToLower()}-{Guid.NewGuid().ToString("N")[..8]}",
                        Category: finding.Category.ToString(),
                        Slug: patternData.Slug,
                        Title: patternData.Title,
                        Problem: patternData.Problem,
                        Solution: patternData.Solution,
                        CodeExample: patternData.CodeExample,
                        Tags: patternData.Tags,
                        CreatedAt: DateTime.UtcNow
                    );
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to extract pattern for finding {FindingId}", finding.Id);
        }

        return null;
    }

    private async Task<RegressionTest?> GenerateRegressionTestAsync(Finding finding, string diff, CancellationToken ct)
    {
        var prompt = $@"Generate a regression test that would have caught this issue.

Finding:
- File: {finding.File}
- Line: {finding.Line}
- Category: {finding.Category}
- Title: {finding.Title}
- Evidence: {finding.Evidence}

Diff context:
{diff[..Math.Min(3000, diff.Length)]}

Output JSON with: test_path, test_code (xUnit for .NET), framework";

        try
        {
            var response = await _modelRouter.CompleteAsync("nemotron", "You are a Senior QA Engineer writing regression tests.", prompt, ct);
            var jsonStart = response.IndexOf('{');
            var jsonEnd = response.LastIndexOf('}') + 1;
            if (jsonStart >= 0 && jsonEnd > jsonStart)
            {
                var json = response.Substring(jsonStart, jsonEnd - jsonStart);
                var testData = JsonSerializer.Deserialize<TestData>(json);
                if (testData != null)
                {
                    return new RegressionTest(
                        Id: $"regression-{finding.Id}",
                        FindingId: finding.Id,
                        TestPath: testData.TestPath,
                        TestCode: testData.TestCode,
                        Framework: testData.Framework
                    );
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to generate regression test for finding {FindingId}", finding.Id);
        }

        return null;
    }

    private async Task<AgentsMdUpdate?> GenerateAgentsMdUpdateAsync(List<Pattern> patterns, CancellationToken ct)
    {
        if (patterns.Count == 0) return null;

        var prompt = $@"Generate AGENTS.md updates based on these new patterns:

{JsonSerializer.Serialize(patterns.Select(p => new { p.Category, p.Title, p.Problem, p.Solution }), new JsonSerializerOptions { WriteIndented = true })}

Output JSON with: section, content, type (Add|Modify|Remove)";

        try
        {
            var response = await _modelRouter.CompleteAsync("nemotron", "You are a Technical Writer updating agent instructions.", prompt, ct);
            var jsonStart = response.IndexOf('{');
            var jsonEnd = response.LastIndexOf('}') + 1;
            if (jsonStart >= 0 && jsonEnd > jsonStart)
            {
                var json = response.Substring(jsonStart, jsonEnd - jsonStart);
                var updateData = JsonSerializer.Deserialize<UpdateData>(json);
                if (updateData != null)
                {
                    return new AgentsMdUpdate(
                        Section: updateData.Section,
                        Content: updateData.Content,
                        Type: Enum.Parse<UpdateType>(updateData.Type)
                    );
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to generate AGENTS.md update");
        }

        return null;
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

    private record PatternData(string Category, string Slug, string Title, string Problem, string Solution, string CodeExample, string[] Tags);
    private record TestData(string TestPath, string TestCode, string Framework);
    private record UpdateData(string Section, string Content, string Type);
}