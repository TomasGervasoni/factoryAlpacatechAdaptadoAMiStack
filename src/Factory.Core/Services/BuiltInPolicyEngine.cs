namespace Factory.Core.Services;

using System.Text.Json;
using Factory.Core.Abstractions;

/// <summary>
/// Deterministic, dependency-free policy engine used by the CLI and the pipeline.
/// It mirrors the intent of policies/*.rego. OPA remains the declarative source of
/// truth and can be evaluated in CI with the OPA CLI; this engine is the local fallback.
/// </summary>
public sealed class BuiltInPolicyEngine : IPolicyEngine
{
    private static readonly HashSet<string> OrchestratorActions =
    [
        "execute_phase", "create_run", "update_run", "read_state", "read_artifact"
    ];

    private static readonly Dictionary<string, HashSet<string>> RoleCapabilities = new(StringComparer.OrdinalIgnoreCase)
    {
        ["orchestrator"] = OrchestratorActions,
        ["spec"] = ["read_context", "write_spec"],
        ["plan"] = ["read_spec", "write_plan"],
        ["builder"] = ["read_plan", "write_files", "run_tests"],
        ["reviewer"] = ["read_diff", "write_findings"],
        ["fixer"] = ["read_findings", "write_files", "run_tests", "commit"],
        ["verify"] = ["read_criteria", "execute_criteria"],
        ["ship"] = ["read_artifacts", "create_pr", "push_branch", "update_ticket"],
        ["learn"] = ["read_artifacts", "write_patterns", "write_regression"]
    };

    private static readonly HashSet<string> ForbiddenActions = new(StringComparer.OrdinalIgnoreCase)
    {
        "push_to_main", "merge_pr", "force_push", "read_secret", "execute_shell",
        "delete_repository", "modify_policies", "disable_audit"
    };

    public Task<PolicyDecision> EvaluateAsync(string policy, object input, CancellationToken ct = default)
    {
        var json = JsonSerializer.Serialize(input);
        return EvaluateAsync(policy, json, ct);
    }

    public Task<PolicyDecision> EvaluateAsync(string policy, string inputJson, CancellationToken ct = default)
    {
        using var document = JsonDocument.Parse(string.IsNullOrWhiteSpace(inputJson) ? "{}" : inputJson);
        var root = document.RootElement;

        var agent = GetString(root, "agent") ?? GetString(root, "role") ?? "anonymous";
        var action = GetString(root, "action") ?? "";
        var target = GetString(root, "target") ?? GetNestedString(root, "resource", "target");

        if (ForbiddenActions.Contains(action))
        {
            return Deny($"Action '{action}' is denied by policy for every agent");
        }

        if (action.Equals("push_branch", StringComparison.OrdinalIgnoreCase) &&
            (string.Equals(target, "main", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(target, "master", StringComparison.OrdinalIgnoreCase)))
        {
            return Deny("Agents cannot push directly to main/master");
        }

        if (!RoleCapabilities.TryGetValue(agent, out var capabilities))
        {
            return Deny($"Unknown or unprivileged agent '{agent}'");
        }

        if (string.Equals(policy, "data.factory.permissions.allow", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(policy, "factory.permissions.allow", StringComparison.OrdinalIgnoreCase))
        {
            if (!capabilities.Contains(action))
            {
                return Deny($"Agent '{agent}' cannot perform '{action}'");
            }

            return Task.FromResult(new PolicyDecision(
                true,
                [],
                new Dictionary<string, object> { ["agent"] = agent, ["action"] = action }));
        }

        return Deny($"Policy '{policy}' is not available in the built-in engine; evaluate it with OPA");
    }

    public Task<bool> IsAllowedAsync(string agent, string action, object resource, CancellationToken ct = default)
    {
        var input = new { agent, action, resource };
        return EvaluateAsync("data.factory.permissions.allow", input, ct)
            .ContinueWith(task => task.Result.Allow, ct, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    private static Task<PolicyDecision> Deny(string reason) =>
        Task.FromResult(new PolicyDecision(false, [reason], new Dictionary<string, object>()));

    private static string? GetString(JsonElement root, string property) =>
        root.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static string? GetNestedString(JsonElement root, string parent, string property)
    {
        if (!root.TryGetProperty(parent, out var nested) || nested.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        return GetString(nested, property);
    }
}
