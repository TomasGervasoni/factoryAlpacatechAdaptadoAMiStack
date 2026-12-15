namespace Factory.Agents;

using Factory.Core.Services;
using Factory.Core.Abstractions;

/// <summary>
/// Factory for creating agents based on mode (offline/online) and agent type.
/// This is a compatibility wrapper around Factory.Core.Services.AgentFactory.
/// </summary>
public static class AgentFactory
{
    public static IAgent CreateSpecAgent(IModelRouter? modelRouter, bool offline)
        => Factory.Core.Services.AgentFactory.CreateSpecAgent(modelRouter, offline);

    public static IAgent CreatePlanAgent(IModelRouter? modelRouter, bool offline)
        => Factory.Core.Services.AgentFactory.CreatePlanAgent(modelRouter, offline);

    public static IAgent CreateBuildAgent(IModelRouter? modelRouter, bool offline)
        => Factory.Core.Services.AgentFactory.CreateBuildAgent(modelRouter, offline);

    public static IAgent CreateReviewAgent(IModelRouter? modelRouter, bool offline)
        => Factory.Core.Services.AgentFactory.CreateReviewAgent(modelRouter, offline);

    public static IAgent CreateVerifyAgent(IModelRouter? modelRouter, bool offline)
        => Factory.Core.Services.AgentFactory.CreateVerifyAgent(modelRouter, offline);

    public static IAgent CreateShipAgent(IModelRouter? modelRouter, bool offline)
        => Factory.Core.Services.AgentFactory.CreateShipAgent(modelRouter, offline);

    public static IAgent CreateLearnAgent(IModelRouter? modelRouter, bool offline)
        => Factory.Core.Services.AgentFactory.CreateLearnAgent(modelRouter, offline);

    /// <summary>
    /// Creates an agent by name for use in the audit panel.
    /// </summary>
    /// <param name="name">The agent name (e.g., "impeccable", "taste-skill", "ui-ux-pro-max", "judge").</param>
    /// <param name="modelRouter">The model router (optional, uses offline agent if null).</param>
    /// <param name="offline">Whether to run in offline mode.</param>
    /// <returns>An agent instance.</returns>
    public static IAgent CreateAgent(string name, IModelRouter? modelRouter = null, bool offline = false)
        => Factory.Core.Services.AgentFactory.CreateAgent(name, modelRouter, offline);
}