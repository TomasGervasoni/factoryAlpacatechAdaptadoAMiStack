namespace Factory.Agents;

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
}