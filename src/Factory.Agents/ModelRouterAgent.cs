namespace Factory.Agents;

using Factory.Core.Abstractions;

/// <summary>
/// Agent that delegates to the ModelRouter for actual model calls.
/// Used in online mode when API keys are available.
/// </summary>
public sealed class ModelRouterAgent : IAgent
{
    private readonly IModelRouter _modelRouter;
    private readonly string _modelName;
    private readonly string _agentName;

    public string Name => _agentName;
    public string Model => _modelName;

    public ModelRouterAgent(IModelRouter modelRouter, string modelName, string agentName)
    {
        _modelRouter = modelRouter;
        _modelName = modelName;
        _agentName = agentName;
    }

    public async Task<string> ExecuteAsync(string prompt, Dictionary<string, object> context, CancellationToken ct = default)
    {
        var systemPrompt = BuildSystemPrompt(context);
        return await _modelRouter.CompleteAsync(_modelName, systemPrompt, prompt, ct);
    }

    public async Task<T> ExecuteStructuredAsync<T>(string prompt, Dictionary<string, object> context, CancellationToken ct = default) where T : class
    {
        var systemPrompt = BuildSystemPrompt(context);
        var jsonPrompt = $"{prompt}\n\nReturn ONLY valid JSON. No markdown fences, no prose.";
        return await _modelRouter.CompleteStructuredAsync<T>(_modelName, systemPrompt, jsonPrompt, ct);
    }

    private string BuildSystemPrompt(Dictionary<string, object> context)
    {
        var featureId = context.GetValueOrDefault("feature_id", "unknown")?.ToString() ?? "unknown";
        var runId = context.GetValueOrDefault("run_id", "unknown")?.ToString() ?? "unknown";
        var basePrompt = $"You are an expert {_agentName} working on feature {featureId} (run: {runId}). Be thorough, precise, and evidence-based.";

        var systemPrompt = context.GetValueOrDefault("system_prompt")?.ToString();
        if (!string.IsNullOrWhiteSpace(systemPrompt))
        {
            return $"{systemPrompt}\n\n{basePrompt}";
        }

        return basePrompt;
    }
}