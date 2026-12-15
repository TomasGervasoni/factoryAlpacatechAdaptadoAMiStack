namespace Factory.Review.Tests;

using Factory.Agents;
using Factory.Core.Abstractions;
using Factory.Core.Models;
using Factory.Core.Services;
using System.Collections.Concurrent;
using System.IO;
using System.Text.Json;
using Xunit;

public sealed class AuditPanelTests
{
    private static PromptLibrary CreatePromptLibraryWithAuditors(params (string path, string content)[] auditors)
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"prompts_test_{Guid.NewGuid()}");
        Directory.CreateDirectory(tempDir);
        
        foreach (var (path, content) in auditors)
        {
            var fullPath = Path.Combine(tempDir, path);
            Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
            File.WriteAllText(fullPath, content);
        }
        
        return new PromptLibrary(tempDir);
    }

    private const string AuditorPrompt = @"You are an expert auditor. Analyze the material and return findings as JSON array:
[{
  ""gravedad"": ""grave|media|leve"",
  ""regla"": ""Rule name"",
  ""evidencia"": ""Specific evidence"",
  ""arreglo"": ""Concrete fix""
}]";

    private const string JudgePrompt = @"You are a judge. Deduplicate findings by Regla+Evidencia. Return ONLY a JSON array of merged findings with the same schema.";

    [Fact]
    public async Task RunsAllAuditors_ReturnsMergedFindings()
    {
        // Arrange - each auditor returns different findings, judge merges them
        var auditorCallCount = 0;
        var modelRouter = new FakeModelRouter(async prompt =>
        {
            if (prompt.Contains("Material:") && prompt.Contains("Findings to deduplicate:"))
            {
                // This is the judge call - return all findings merged
                return "[{\"gravedad\":\"grave\",\"regla\":\"Rule1\",\"evidencia\":\"Evidence1\",\"arreglo\":\"Fix1\",\"auditor\":\"auditor1\"},{\"gravedad\":\"media\",\"regla\":\"Rule2\",\"evidencia\":\"Evidence2\",\"arreglo\":\"Fix2\",\"auditor\":\"auditor2\"}]";
            }
            
            auditorCallCount++;
            if (auditorCallCount == 1)
                return "[{\"gravedad\":\"grave\",\"regla\":\"Rule1\",\"evidencia\":\"Evidence1\",\"arreglo\":\"Fix1\"}]";
            return "[{\"gravedad\":\"media\",\"regla\":\"Rule2\",\"evidencia\":\"Evidence2\",\"arreglo\":\"Fix2\"}]";
        });

        var prompts = CreatePromptLibraryWithAuditors(
            ("skills/impeccable/auditor.md", AuditorPrompt),
            ("skills/taste-skill/auditor.md", AuditorPrompt),
            ("design/juez.md", JudgePrompt));
        var panel = new Factory.Core.Services.AuditPanel(modelRouter, prompts, maxParallel: 3, offline: false);

        var auditors = new[]
        {
            new Factory.Core.Models.AuditorSpec("auditor1", "skills/impeccable/auditor.md"),
            new Factory.Core.Models.AuditorSpec("auditor2", "skills/taste-skill/auditor.md"),
        };

        // Act
        var report = await panel.RunAsync(auditors, "test material", CancellationToken.None);

        // Assert
        Assert.Equal(2, report.Findings.Count);
        Assert.Equal(1, report.Graves);
        Assert.Equal(1, report.Medias);
        Assert.Equal(0, report.Leves);
        Assert.Empty(report.CaidosAuditors);
    }

    [Fact]
    public async Task RespectsMaxParallel()
    {
        // Arrange
        var concurrentCount = 0;
        var maxConcurrent = 0;
        var gate = new SemaphoreSlim(0, 6);
        var releaseGate = new SemaphoreSlim(0, 6);
        var auditorCallCount = 0;

        var modelRouter = new FakeModelRouter(async prompt =>
        {
            if (prompt.Contains("Material:") && prompt.Contains("Findings to deduplicate:"))
            {
                // Judge call - return all 6 findings
                var findings = new List<object>();
                for (int i = 1; i <= 6; i++)
                {
                    findings.Add(new { gravedad = "media", regla = $"Rule{i}", evidencia = $"Evidence{i}", arreglo = $"Fix{i}", auditor = $"auditor{i-1}" });
                }
                return JsonSerializer.Serialize(findings);
            }
            
            var current = Interlocked.Increment(ref concurrentCount);
            int observed;
            do
            {
                observed = maxConcurrent;
                if (current <= observed) break;
            } while (Interlocked.CompareExchange(ref maxConcurrent, current, observed) != observed);
            await gate.WaitAsync();
            await releaseGate.WaitAsync();
            Interlocked.Decrement(ref concurrentCount);
            
            auditorCallCount++;
            return $"[{{\"gravedad\":\"media\",\"regla\":\"Rule{auditorCallCount}\",\"evidencia\":\"Evidence{auditorCallCount}\",\"arreglo\":\"Fix{auditorCallCount}\"}}]";
        });

        var auditorPrompts = Enumerable.Range(0, 6).Select(i => ($"skills/test{i}/auditor.md", AuditorPrompt)).ToArray();
        var allPrompts = auditorPrompts.Concat(new[] { ("design/juez.md", JudgePrompt) }).ToArray();
        var prompts = CreatePromptLibraryWithAuditors(allPrompts);
        var panel = new Factory.Core.Services.AuditPanel(modelRouter, prompts, maxParallel: 3, offline: false);

        var auditors = Enumerable.Range(0, 6).Select(i => new Factory.Core.Models.AuditorSpec($"auditor{i}", $"skills/test{i}/auditor.md")).ToArray();

        // Act
        var task = panel.RunAsync(auditors, "test material", CancellationToken.None);

        // Wait for all to start
        await Task.Delay(100);
        gate.Release(6);
        releaseGate.Release(6);

        var report = await task;

        // Assert
        Assert.True(maxConcurrent <= 3, $"Max concurrent was {maxConcurrent}, expected <= 3");
        Assert.Equal(6, report.Findings.Count);
        Assert.Empty(report.CaidosAuditors);
    }

    [Fact]
    public async Task Retries429_ThenSucceeds()
    {
        // Arrange
        var attempt = 0;
        var delays = new List<TimeSpan>();
        var modelRouter = new FakeModelRouter(async prompt =>
        {
            if (prompt.Contains("Material:") && prompt.Contains("Findings to deduplicate:"))
            {
                return "[{\"gravedad\":\"leve\",\"regla\":\"Rule1\",\"evidencia\":\"Evidence1\",\"arreglo\":\"Fix1\"}]";
            }
            
            attempt++;
            if (attempt <= 2)
            {
                throw new HttpRequestException("429 Too Many Requests");
            }
            return "[{\"gravedad\":\"leve\",\"regla\":\"Rule1\",\"evidencia\":\"Evidence1\",\"arreglo\":\"Fix1\"}]";
        });

        var prompts = CreatePromptLibraryWithAuditors(
            ("skills/test/auditor.md", AuditorPrompt),
            ("design/juez.md", JudgePrompt));
        var panel = new Factory.Core.Services.AuditPanel(
            modelRouter,
            prompts,
            maxParallel: 3,
            retryDelay: a => { delays.Add(TimeSpan.FromMilliseconds(10 * a)); return TimeSpan.FromMilliseconds(10 * a); },
            offline: false);

        var auditors = new[] { new Factory.Core.Models.AuditorSpec("auditor1", "skills/test/auditor.md") };

        // Act
        var report = await panel.RunAsync(auditors, "test material", CancellationToken.None);

        // Assert
        Assert.Equal(3, attempt);
        Assert.Equal(2, delays.Count);
        Assert.Single(report.Findings);
        Assert.Equal(0, report.Graves);
        Assert.Equal(0, report.Medias);
        Assert.Equal(1, report.Leves);
        Assert.Empty(report.CaidosAuditors);
    }

    [Fact]
    public async Task AuditorFails_MarkedCaido_OthersKept()
    {
        // Arrange - first auditor succeeds, second fails
        var auditorCallCount = 0;
        var modelRouter = new FakeModelRouter(async prompt =>
        {
            if (prompt.Contains("Material:") && prompt.Contains("Findings to deduplicate:"))
            {
                return "[{\"gravedad\":\"media\",\"regla\":\"Rule1\",\"evidencia\":\"Evidence1\",\"arreglo\":\"Fix1\",\"auditor\":\"good-auditor\"}]";
            }
            
            auditorCallCount++;
            if (auditorCallCount == 1)
                return "[{\"gravedad\":\"media\",\"regla\":\"Rule1\",\"evidencia\":\"Evidence1\",\"arreglo\":\"Fix1\"}]";
            throw new InvalidOperationException("Simulated failure");
        });

        var prompts = CreatePromptLibraryWithAuditors(
            ("skills/good/auditor.md", AuditorPrompt),
            ("skills/bad/auditor.md", AuditorPrompt),
            ("design/juez.md", JudgePrompt));
        var panel = new Factory.Core.Services.AuditPanel(modelRouter, prompts, maxParallel: 3, offline: false);

        var auditors = new[]
        {
            new Factory.Core.Models.AuditorSpec("good-auditor", "skills/good/auditor.md"),
            new Factory.Core.Models.AuditorSpec("bad-auditor", "skills/bad/auditor.md"),
        };

        // Act
        var report = await panel.RunAsync(auditors, "test material", CancellationToken.None);

        // Assert - first auditor succeeds, second fails and is marked caido
        Assert.Single(report.Findings);
        Assert.Single(report.CaidosAuditors);
        Assert.Contains("bad-auditor", report.CaidosAuditors);
    }

    [Fact]
    public async Task Dedupes_SameRuleAndEvidence()
    {
        // Arrange - single auditor returns duplicate findings, judge deduplicates
        var modelRouter = new FakeModelRouter(async prompt =>
        {
            if (prompt.Contains("Material:") && prompt.Contains("Findings to deduplicate:"))
            {
                // Judge returns deduplicated findings
                return "[{\"gravedad\":\"grave\",\"regla\":\"DuplicateRule\",\"evidencia\":\"SameEvidence\",\"arreglo\":\"Fix1\",\"auditor\":\"auditor1\"},{\"gravedad\":\"leve\",\"regla\":\"UniqueRule\",\"evidencia\":\"UniqueEvidence\",\"arreglo\":\"Fix3\",\"auditor\":\"auditor1\"}]";
            }
            
            return "[{\"gravedad\":\"grave\",\"regla\":\"DuplicateRule\",\"evidencia\":\"SameEvidence\",\"arreglo\":\"Fix1\"},{\"gravedad\":\"media\",\"regla\":\"DuplicateRule\",\"evidencia\":\"SameEvidence\",\"arreglo\":\"Fix2\"},{\"gravedad\":\"leve\",\"regla\":\"UniqueRule\",\"evidencia\":\"UniqueEvidence\",\"arreglo\":\"Fix3\"}]";
        });

        var prompts = CreatePromptLibraryWithAuditors(
            ("skills/a1/auditor.md", AuditorPrompt),
            ("design/juez.md", JudgePrompt));
        var panel = new Factory.Core.Services.AuditPanel(modelRouter, prompts, maxParallel: 3, offline: false);

        // Single auditor that returns duplicate findings
        var auditors = new[]
        {
            new Factory.Core.Models.AuditorSpec("auditor1", "skills/a1/auditor.md"),
        };

        // Act
        var report = await panel.RunAsync(auditors, "test material", CancellationToken.None);

        // Assert - judge deduplicates by Regla+Evidencia
        Assert.Equal(2, report.Findings.Count);
        Assert.Equal(1, report.Graves);
        Assert.Equal(0, report.Medias);
        Assert.Equal(1, report.Leves);
    }

    [Fact]
    public async Task Counts_GravesMediasLeves()
    {
        // Arrange
        var modelRouter = new FakeModelRouter(async prompt =>
        {
            if (prompt.Contains("Material:") && prompt.Contains("Findings to deduplicate:"))
            {
                return "[{\"gravedad\":\"grave\",\"regla\":\"Rule1\",\"evidencia\":\"E1\",\"arreglo\":\"F1\"},{\"gravedad\":\"GRAVE\",\"regla\":\"Rule2\",\"evidencia\":\"E2\",\"arreglo\":\"F2\"},{\"gravedad\":\"media\",\"regla\":\"Rule3\",\"evidencia\":\"E3\",\"arreglo\":\"F3\"},{\"gravedad\":\"MEDIA\",\"regla\":\"Rule4\",\"evidencia\":\"E4\",\"arreglo\":\"F4\"},{\"gravedad\":\"leve\",\"regla\":\"Rule5\",\"evidencia\":\"E5\",\"arreglo\":\"F5\"},{\"gravedad\":\"LEVE\",\"regla\":\"Rule6\",\"evidencia\":\"E6\",\"arreglo\":\"F6\"}]";
            }
            
            return "[{\"gravedad\":\"grave\",\"regla\":\"Rule1\",\"evidencia\":\"E1\",\"arreglo\":\"F1\"},{\"gravedad\":\"GRAVE\",\"regla\":\"Rule2\",\"evidencia\":\"E2\",\"arreglo\":\"F2\"},{\"gravedad\":\"media\",\"regla\":\"Rule3\",\"evidencia\":\"E3\",\"arreglo\":\"F3\"},{\"gravedad\":\"MEDIA\",\"regla\":\"Rule4\",\"evidencia\":\"E4\",\"arreglo\":\"F4\"},{\"gravedad\":\"leve\",\"regla\":\"Rule5\",\"evidencia\":\"E5\",\"arreglo\":\"F5\"},{\"gravedad\":\"LEVE\",\"regla\":\"Rule6\",\"evidencia\":\"E6\",\"arreglo\":\"F6\"}]";
        });

        var prompts = CreatePromptLibraryWithAuditors(
            ("skills/test/auditor.md", AuditorPrompt),
            ("design/juez.md", JudgePrompt));
        var panel = new Factory.Core.Services.AuditPanel(modelRouter, prompts, maxParallel: 3, offline: false);

        var auditors = new[] { new Factory.Core.Models.AuditorSpec("auditor1", "skills/test/auditor.md") };

        // Act
        var report = await panel.RunAsync(auditors, "test material", CancellationToken.None);

        // Assert - case-insensitive counting
        Assert.Equal(2, report.Graves);
        Assert.Equal(2, report.Medias);
        Assert.Equal(2, report.Leves);
        Assert.Equal(6, report.Findings.Count);
    }

    [Fact]
    public async Task EmptyAuditors_ReturnsEmptyReport()
    {
        // Arrange
        var modelRouter = new FakeModelRouter(async _ => throw new InvalidOperationException("Should not be called"));
        var prompts = CreatePromptLibraryWithAuditors();
        var panel = new Factory.Core.Services.AuditPanel(modelRouter, prompts, offline: false);

        // Act
        var report = await panel.RunAsync([], "test material", CancellationToken.None);

        // Assert
        Assert.Empty(report.Findings);
        Assert.Empty(report.CaidosAuditors);
        Assert.Equal(0, report.Graves);
        Assert.Equal(0, report.Medias);
        Assert.Equal(0, report.Leves);
    }

    [Fact]
    public async Task InvalidJsonFromAuditor_ReturnsEmptyFindings()
    {
        // Arrange
        var modelRouter = new FakeModelRouter(async prompt =>
        {
            if (prompt.Contains("Material:") && prompt.Contains("Findings to deduplicate:"))
            {
                return "[]";
            }
            return "not valid json";
        });
        var prompts = CreatePromptLibraryWithAuditors(
            ("skills/test/auditor.md", AuditorPrompt),
            ("design/juez.md", JudgePrompt));
        var panel = new Factory.Core.Services.AuditPanel(modelRouter, prompts, offline: false);

        var auditors = new[] { new Factory.Core.Models.AuditorSpec("auditor1", "skills/test/auditor.md") };

        // Act
        var report = await panel.RunAsync(auditors, "test material", CancellationToken.None);

        // Assert - auditor returns invalid JSON, findings empty, but auditor NOT marked as caido (parse error is not an exception)
        Assert.Empty(report.Findings);
        Assert.Empty(report.CaidosAuditors);
    }

    [Fact]
    public async Task MissingPromptFile_ThrowsAndMarksCaido()
    {
        // Arrange
        var modelRouter = new FakeModelRouter(async _ => "[{\"gravedad\":\"grave\",\"regla\":\"Rule\",\"evidencia\":\"E\",\"arreglo\":\"F\"}]");
        var prompts = CreatePromptLibraryWithAuditors(); // No auditor prompts
        var panel = new Factory.Core.Services.AuditPanel(modelRouter, prompts, offline: false);

        var auditors = new[] { new Factory.Core.Models.AuditorSpec("auditor1", "nonexistent/auditor.md") };

        // Act
        var report = await panel.RunAsync(auditors, "test material", CancellationToken.None);

        // Assert
        Assert.Empty(report.Findings);
        Assert.Single(report.CaidosAuditors);
        Assert.Contains("auditor1", report.CaidosAuditors);
    }

    private sealed class FakeModelRouter : IModelRouter
    {
        private readonly Func<string, Task<string>> _responder;

        public FakeModelRouter(Func<string, Task<string>> responder)
        {
            _responder = responder;
        }

        public Task<string> CompleteAsync(string model, string systemPrompt, string userPrompt, CancellationToken ct = default)
        {
            return _responder(userPrompt);
        }

        public Task<T> CompleteStructuredAsync<T>(string model, string systemPrompt, string userPrompt, CancellationToken ct = default) where T : class
        {
            throw new NotImplementedException();
        }

        public IReadOnlyList<string> AvailableModels => ["test-model"];
    }
}