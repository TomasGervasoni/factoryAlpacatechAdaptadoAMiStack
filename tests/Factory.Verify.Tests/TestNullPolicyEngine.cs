namespace Factory.Verify.Tests;

using Factory.Core.Abstractions;
using System.Threading.Tasks;

/// <summary>
/// Null policy engine for testing - allows everything.
/// </summary>
public sealed class TestNullPolicyEngine : IPolicyEngine
{
    public Task<PolicyDecision> EvaluateAsync(string policy, object input, CancellationToken ct = default) 
        => Task.FromResult(new PolicyDecision(true, [], new()));
    
    public Task<PolicyDecision> EvaluateAsync(string policy, string inputJson, CancellationToken ct = default) 
        => Task.FromResult(new PolicyDecision(true, [], new()));
    
    public Task<bool> IsAllowedAsync(string agent, string action, object resource, CancellationToken ct = default) 
        => Task.FromResult(true);
}