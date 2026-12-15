namespace Factory.Core.Services;

using Factory.Core.Abstractions;

/// <summary>
/// Factory for creating agents based on mode (offline/online) and agent type.
/// </summary>
public static class AgentFactory
{
    public static IAgent CreateSpecAgent(IModelRouter? modelRouter, bool offline)
    {
        if (offline || modelRouter == null)
            return new OfflineAgent();
        return new ModelRouterAgent(modelRouter, "nemotron", "SpecAgent");
    }

    public static IAgent CreatePlanAgent(IModelRouter? modelRouter, bool offline)
    {
        if (offline || modelRouter == null)
            return new OfflineAgent();
        return new ModelRouterAgent(modelRouter, "nemotron", "PlanAgent");
    }

    public static IAgent CreateBuildAgent(IModelRouter? modelRouter, bool offline)
    {
        if (offline || modelRouter == null)
            return new OfflineAgent();
        return new ModelRouterAgent(modelRouter, "nemotron", "BuildAgent");
    }

    public static IAgent CreateReviewAgent(IModelRouter? modelRouter, bool offline)
    {
        if (offline || modelRouter == null)
            return new OfflineAgent();
        return new ModelRouterAgent(modelRouter, "nemotron", "ReviewAgent");
    }

    public static IAgent CreateVerifyAgent(IModelRouter? modelRouter, bool offline)
    {
        if (offline || modelRouter == null)
            return new OfflineAgent();
        return new ModelRouterAgent(modelRouter, "nemotron", "VerifyAgent");
    }

    public static IAgent CreateShipAgent(IModelRouter? modelRouter, bool offline)
    {
        if (offline || modelRouter == null)
            return new OfflineAgent();
        return new ModelRouterAgent(modelRouter, "nemotron", "ShipAgent");
    }

    public static IAgent CreateLearnAgent(IModelRouter? modelRouter, bool offline)
    {
        if (offline || modelRouter == null)
            return new OfflineAgent();
        return new ModelRouterAgent(modelRouter, "nemotron", "LearnAgent");
    }

    /// <summary>
    /// Creates an agent by name for use in the audit panel.
    /// </summary>
    /// <param name="name">The agent name (e.g., "impeccable", "taste-skill", "ui-ux-pro-max", "judge").</param>
    /// <param name="modelRouter">The model router (optional, uses offline agent if null).</param>
    /// <param name="offline">Whether to run in offline mode.</param>
    /// <returns>An agent instance.</returns>
    public static IAgent CreateAgent(string name, IModelRouter? modelRouter = null, bool offline = false)
    {
        if (offline || modelRouter == null)
            return new OfflineAgent();
        return new ModelRouterAgent(modelRouter, "nemotron", name);
    }
}