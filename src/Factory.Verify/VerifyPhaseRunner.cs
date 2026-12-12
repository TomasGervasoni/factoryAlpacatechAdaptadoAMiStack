namespace Factory.Verify;

using Factory.Core.Abstractions;
using Factory.Core.Models;
using Factory.Core.Services;
using Factory.Orchestration;
using Microsoft.Extensions.Logging;
using System.Diagnostics;
using System.Text.Json;
using ThreadTask = System.Threading.Tasks.Task;

public class VerifyPhaseRunner : IPhaseRunner
{
    private readonly IArtifactStore _artifactStore;
    private readonly ILogger<VerifyPhaseRunner> _logger;

    public RunPhase Phase => RunPhase.Verify;

    public VerifyPhaseRunner(IArtifactStore artifactStore, ILogger<VerifyPhaseRunner> logger)
    {
        _artifactStore = artifactStore;
        _logger = logger;
    }

    public async Task<PhaseResult> ExecuteAsync(Run run, CancellationToken ct)
    {
        var startTime = DateTime.UtcNow;

        try
        {
            var criteriaContent = await _artifactStore.LoadAsync(run.Id, "spec", "criteria.json", ct);
            if (criteriaContent == null)
                throw new InvalidOperationException("Criteria not found. Run Spec phase first.");

            var criteria = JsonSerializer.Deserialize<CriteriaJson>(criteriaContent) ?? new CriteriaJson(run.FeatureId, []);

            var results = new List<CriterionResult>();

            foreach (var criterion in criteria.Criteria)
            {
                var criterionStart = DateTime.UtcNow;
                try
                {
                    var (passed, output, error) = await ExecuteCriterionAsync(criterion, ct);
                    results.Add(new CriterionResult(
                        CriterionId: criterion.Id,
                        Passed: passed,
                        Output: output,
                        Error: error,
                        Duration: DateTime.UtcNow - criterionStart
                    ));
                }
                catch (Exception ex)
                {
                    results.Add(new CriterionResult(
                        CriterionId: criterion.Id,
                        Passed: false,
                        Output: "",
                        Error: ex.Message,
                        Duration: DateTime.UtcNow - criterionStart
                    ));
                }
            }

            var gaps = results
                .Where(r => !r.Passed)
                .Select(r => new Gap(
                    CriterionId: r.CriterionId,
                    Description: r.Error ?? "Criterion failed",
                    SuggestedAction: "Review implementation and fix"))
                .ToArray();

            var allPassed = results.All(r => r.Passed);

            return new PhaseResult(
                Success: allPassed,
                OutputPath: "verify-results.json",
                ErrorMessage: allPassed ? null : $"{gaps.Length} criteria failed",
                Duration: DateTime.UtcNow - startTime,
                Artifacts: new Dictionary<string, object>
                {
                    ["results"] = results,
                    ["gaps"] = gaps,
                    ["all_passed"] = allPassed
                }
            );
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Verify phase failed for run {RunId}", run.Id);
            return new PhaseResult(
                Success: false,
                OutputPath: null,
                ErrorMessage: ex.Message,
                Duration: DateTime.UtcNow - startTime,
                Artifacts: new Dictionary<string, object>()
            );
        }
    }

    private async Task<(bool Passed, string Output, string? Error)> ExecuteCriterionAsync(AcceptanceCriterionJson criterion, CancellationToken ct)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = OperatingSystem.IsWindows() ? "cmd.exe" : "/bin/sh",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Directory.GetCurrentDirectory()
        };

        if (OperatingSystem.IsWindows())
        {
            startInfo.Arguments = $"/c {criterion.Script}";
        }
        else
        {
            startInfo.ArgumentList.Add("-c");
            startInfo.ArgumentList.Add(criterion.Script);
        }

        using var process = Process.Start(startInfo);
        if (process == null)
            return (false, "", "Failed to start process");

        var outputTask = process.StandardOutput.ReadToEndAsync();
        var errorTask = process.StandardError.ReadToEndAsync();

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(Math.Max(1, criterion.TimeoutSeconds)));
        try
        {
            await process.WaitForExitAsync(timeoutCts.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            process.Kill(entireProcessTree: true);
            return (false, "", $"Timeout after {criterion.TimeoutSeconds}s");
        }

        var output = await outputTask;
        var error = await errorTask;

        return (process.ExitCode == 0, output, process.ExitCode != 0 ? error : null);
    }

    private record CriteriaJson(string FeatureId, AcceptanceCriterionJson[] Criteria);

    private record AcceptanceCriterionJson(string Id, string Description, string Script, string Type, int TimeoutSeconds);
}