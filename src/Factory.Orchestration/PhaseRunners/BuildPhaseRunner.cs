namespace Factory.Orchestration.PhaseRunners;

using Factory.Core;
using Factory.Core.Abstractions;
using Factory.Core.Models;
using Factory.Orchestration;
using Microsoft.Extensions.Logging;
using System.Text.Json;

public class BuildPhaseRunner : IPhaseRunner
{
    private readonly IAgent _buildAgent;
    private readonly IArtifactStore _artifactStore;
    private readonly IPolicyEngine _policyEngine;
    private readonly ILogger<BuildPhaseRunner> _logger;
    private readonly int _maxParallelism;
    private readonly RepoContext _repo;

    public RunPhase Phase => RunPhase.Build;

    public BuildPhaseRunner(IAgent buildAgent, IArtifactStore artifactStore, IPolicyEngine policyEngine, ILogger<BuildPhaseRunner> logger, int maxParallelism = 4, RepoContext? repo = null)
    {
        _buildAgent = buildAgent;
        _artifactStore = artifactStore;
        _policyEngine = policyEngine;
        _logger = logger;
        _maxParallelism = maxParallelism;
        _repo = repo ?? new RepoContext(Directory.GetCurrentDirectory());
    }

    public async Task<PhaseResult> ExecuteAsync(Run run, CancellationToken ct)
    {
        var startTime = DateTime.UtcNow;

        try
        {
            var tasksContent = await _artifactStore.LoadAsync(run.Id, "plan", "tasks.json", ct);
            var specContent = await _artifactStore.LoadAsync(run.Id, "spec", "spec.md", ct);
            var contextContent = await _artifactStore.LoadAsync(run.Id, "spec", "context.json", ct);

            if (tasksContent == null)
                throw new InvalidOperationException("Tasks not found. Run Plan phase first.");

            var tasks = JsonSerializer.Deserialize<TaskJson[]>(tasksContent) ?? [];
            var spec = specContent ?? "";
            var context = contextContent ?? "{}";

            var orderedTasks = TopologicalSort(tasks);
            var completedTasks = new HashSet<string>();
            var taskResults = new List<TaskResult>();

            var semaphore = new SemaphoreSlim(_maxParallelism);

            var tasksToRun = orderedTasks
                .Where(t => t.DependsOn.All(d => completedTasks.Contains(d)))
                .ToList();

            while (tasksToRun.Count > 0)
            {
                var batch = tasksToRun.Take(_maxParallelism).ToList();
                tasksToRun = tasksToRun.Skip(_maxParallelism).ToList();

                var batchTasks = batch.Select(async task =>
                {
                    await semaphore.WaitAsync(ct);
                    try
                    {
                        foreach (var f in task.Files)
                        {
                            if (!_repo.Contains(f))
                            {
                                return new TaskResult(task.Id, false, $"Archivo fuera de la carpeta del proyecto: {f}", Array.Empty<string>());
                            }
                        }

                        if (!await _policyEngine.IsAllowedAsync("builder", "write_files", new { task.Id, task.Files }, ct))
                        {
                            return new TaskResult(task.Id, false, "Policy denied file writes", Array.Empty<string>());
                        }

                        var result = await ExecuteTaskAsync(run, task, spec, context, completedTasks, ct);
                        lock (completedTasks)
                        {
                            if (result.Success) completedTasks.Add(task.Id);
                        }
                        return result;
                    }
                    finally
                    {
                        semaphore.Release();
                    }
                }).ToArray();

                var results = await System.Threading.Tasks.Task.WhenAll(batchTasks);
                taskResults.AddRange(results);

                var newlyCompleted = results.Where(r => r.Success).Select(r => r.TaskId).ToHashSet();
                tasksToRun.AddRange(orderedTasks
                    .Where(t => !completedTasks.Contains(t.Id) && !tasksToRun.Contains(t) && t.DependsOn.All(d => completedTasks.Contains(d) || newlyCompleted.Contains(d))));
            }

            var allSuccess = taskResults.All(r => r.Success);
            var commitMessage = allSuccess ? $"feat({run.FeatureId}): implement all tasks" : $"feat({run.FeatureId}): partial implementation (some tasks failed)";

            return new PhaseResult(
                Success: allSuccess,
                OutputPath: commitMessage,
                ErrorMessage: allSuccess ? null : "Some tasks failed",
                Duration: DateTime.UtcNow - startTime,
                Artifacts: new Dictionary<string, object>
                {
                    ["task_results"] = taskResults,
                    ["commit_message"] = commitMessage
                }
            );
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Build phase failed for run {RunId}", run.Id);
            return new PhaseResult(
                Success: false,
                OutputPath: null,
                ErrorMessage: ex.Message,
                Duration: DateTime.UtcNow - startTime,
                Artifacts: new Dictionary<string, object>()
            );
        }
    }

    private async Task<TaskResult> ExecuteTaskAsync(Run run, TaskJson task, string spec, string context, HashSet<string> completedTasks, CancellationToken ct)
    {
        var taskContext = new Dictionary<string, object>
        {
            ["feature_id"] = run.FeatureId,
            ["run_id"] = run.Id,
            ["task"] = task,
            ["spec_slice"] = ExtractSpecSlice(spec, task),
            ["completed_tasks"] = completedTasks.ToArray()
        };

        var prompt = $@"You are a Senior Developer implementing a single atomic task.
Task: {task.Title}
Files to modify: {string.Join(", ", task.Files)}
Test to pass: {task.TestFilter}
Dependencies completed: {string.Join(", ", task.DependsOn)}

Context:
{context}

Spec slice relevant to this task:
{ExtractSpecSlice(spec, task)}

Implement the task. Write ONLY the code changes needed. Output as unified diff format.";

        var diff = await _buildAgent.ExecuteAsync(prompt, taskContext, ct);

        return new TaskResult(task.Id, true, diff, task.Files);
    }

    private string ExtractSpecSlice(string spec, TaskJson task)
    {
        return $"[Spec slice for task {task.Id} - {task.Title}]\n{spec[..Math.Min(2000, spec.Length)]}";
    }

    private TaskJson[] TopologicalSort(TaskJson[] tasks)
    {
        var dict = tasks.ToDictionary(t => t.Id);
        var visited = new HashSet<string>();
        var result = new List<TaskJson>();

        void Visit(string id)
        {
            if (visited.Contains(id)) return;
            visited.Add(id);
            if (dict.TryGetValue(id, out var task))
            {
                foreach (var dep in task.DependsOn)
                    Visit(dep);
                result.Add(task);
            }
        }

        foreach (var task in tasks)
            Visit(task.Id);

        return result.ToArray();
    }

    private record TaskJson(string Id, string Title, string Type, string[] Files, string TestFilter, string[] DependsOn, string EstimatedEffort, Dictionary<string, object> Context);

    private record TaskResult(string TaskId, bool Success, string Output, string[] Files);
}