namespace Factory.Core.Abstractions;

public interface IPolicyEngine
{
    Task<PolicyDecision> EvaluateAsync(string policy, object input, CancellationToken ct = default);
    Task<PolicyDecision> EvaluateAsync(string policy, string inputJson, CancellationToken ct = default);
    Task<bool> IsAllowedAsync(string agent, string action, object resource, CancellationToken ct = default);
}

public record PolicyDecision(
    bool Allow,
    string[] Reasons,
    Dictionary<string, object> Metadata
);