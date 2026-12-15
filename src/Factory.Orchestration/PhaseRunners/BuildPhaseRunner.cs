namespace Factory.Orchestration.PhaseRunners;

using Factory.Core;
using Factory.Core.Abstractions;
using Factory.Core.Models;
using Factory.Core.Services;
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
    private readonly PromptLibrary _prompts;

    public RunPhase Phase => RunPhase.Build;

    public BuildPhaseRunner(IAgent buildAgent, IArtifactStore artifactStore, IPolicyEngine policyEngine, ILogger<BuildPhaseRunner> logger, int maxParallelism = 4, RepoContext? repo = null, PromptLibrary? prompts = null)
    {
        _buildAgent = buildAgent;
        _artifactStore = artifactStore;
        _policyEngine = policyEngine;
        _logger = logger;
        _maxParallelism = maxParallelism;
        _repo = repo ?? new RepoContext(Directory.GetCurrentDirectory());
        _prompts = prompts ?? new PromptLibrary(PromptLibrary.FindRoot(Directory.GetCurrentDirectory()));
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

            // Read-only mode: don't execute tasks that write, just produce proposed.md
            if (_repo.ReadOnly)
            {
                var proposedContent = GenerateProposedMarkdown(run.FeatureId, orderedTasks);
                var artifactPath = await _artifactStore.SaveAsync(run.Id, "build", "proposed.md", proposedContent, ct);

                _logger.LogInformation("ReadOnly mode: Build phase generated proposed.md with {TaskCount} tasks", orderedTasks.Length);

                return new PhaseResult(
                    Success: true,
                    OutputPath: artifactPath,
                    ErrorMessage: null,
                    Duration: DateTime.UtcNow - startTime,
                    Artifacts: new Dictionary<string, object>
                    {
                        ["proposed_path"] = artifactPath,
                        ["task_count"] = orderedTasks.Length
                    }
                );
            }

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

    private string GenerateProposedMarkdown(string featureId, TaskJson[] tasks)
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"# Proposed Changes for Feature: {featureId}");
        sb.AppendLine();
        sb.AppendLine($"Generated at: {DateTime.UtcNow:yyyy-MM-dd HH:mm:ss} UTC");
        sb.AppendLine($"Total tasks: {tasks.Length}");
        sb.AppendLine();
        sb.AppendLine("## Tasks and Files to Modify");
        sb.AppendLine();

        foreach (var task in tasks)
        {
            sb.AppendLine($"### {task.Id}: {task.Title}");
            sb.AppendLine($"**Type:** {task.Type}");
            sb.AppendLine($"**Estimated Effort:** {task.EstimatedEffort}");
            sb.AppendLine($"**Dependencies:** {(task.DependsOn.Length > 0 ? string.Join(", ", task.DependsOn) : "(none)")}");
            sb.AppendLine();
            sb.AppendLine("**Files to modify:**");
            if (task.Files.Length > 0)
            {
                foreach (var file in task.Files)
                {
                    sb.AppendLine($"- `{file}`");
                }
            }
            else
            {
                sb.AppendLine("- *(no files specified)*");
            }
            sb.AppendLine();
            sb.AppendLine($"**Test Filter:** {task.TestFilter}");
            sb.AppendLine();
            sb.AppendLine("---");
            sb.AppendLine();
        }

        return sb.ToString();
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

        // Add design rules for frontend tasks
        var systemPromptParts = new List<string>();
        
        if (RuleSelector.IsFrontTask(task.Type, task.Files))
        {
            var designRules = _prompts.Load("skills/reglas-diseno.md");
            if (!string.IsNullOrWhiteSpace(designRules))
            {
                systemPromptParts.Add(designRules);
            }

            systemPromptParts.Add(_prompts.Load("reglas/checklist-web.md"));
        }

        // Seguridad y lógica de negocio van en todo ticket.
        systemPromptParts.Add(_prompts.Load("reglas/seguridad-web.md"));
        systemPromptParts.Add(_prompts.Load("reglas/negocio-y-calidad.md"));

        // Add payment rules if spec mentions payments
        if (RuleSelector.MentionsPayments(spec))
        {
            var paymentRules = _prompts.Load("reglas/pagos-mercadopago.md");
            if (!string.IsNullOrWhiteSpace(paymentRules))
            {
                systemPromptParts.Add(paymentRules);
            }
        }

        systemPromptParts.RemoveAll(string.IsNullOrWhiteSpace);
        if (systemPromptParts.Count > 0)
        {
            taskContext["system_prompt"] = string.Join("\n\n---\n\n", systemPromptParts);
        }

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