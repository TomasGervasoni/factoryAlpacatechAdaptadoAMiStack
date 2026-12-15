namespace Factory.Agents;

using Factory.Core.Services;
using Factory.Core.Abstractions;

/// <summary>
/// Compatibility wrapper for Factory.Core.Services.ModelRouterAgent.
/// </summary>
public sealed class ModelRouterAgent : Factory.Core.Services.ModelRouterAgent
{
    public ModelRouterAgent(IModelRouter modelRouter, string modelName, string agentName)
        : base(modelRouter, modelName, agentName)
    {
    }
}