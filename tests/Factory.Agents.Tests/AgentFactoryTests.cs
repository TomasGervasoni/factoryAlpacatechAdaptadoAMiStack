namespace Factory.Agents.Tests;

using Factory.Agents;
using Factory.Core.Abstractions;

public sealed class AgentFactoryTests
{
    [Fact]
    public void CreateSpecAgent_Returns_OfflineAgent_When_Offline_True()
    {
        var agent = AgentFactory.CreateSpecAgent(modelRouter: null, offline: true);

        Assert.IsType<OfflineAgent>(agent);
        Assert.Equal("offline", agent.Name);
        Assert.Equal("offline", agent.Model);
    }

    [Fact]
    public void CreateSpecAgent_Returns_OfflineAgent_When_ModelRouter_Null()
    {
        var agent = AgentFactory.CreateSpecAgent(modelRouter: null, offline: false);

        Assert.IsType<OfflineAgent>(agent);
    }

    [Fact]
    public void CreateSpecAgent_Returns_ModelRouterAgent_When_Online_And_Router_Provided()
    {
        var fakeRouter = new FakeModelRouter();
        var agent = AgentFactory.CreateSpecAgent(fakeRouter, offline: false);

        Assert.IsType<ModelRouterAgent>(agent);
        var routerAgent = (ModelRouterAgent)agent;
        Assert.Equal("nemotron", routerAgent.Model);
        Assert.Equal("SpecAgent", routerAgent.Name);
    }

    [Fact]
    public void CreatePlanAgent_Returns_OfflineAgent_When_Offline_True()
    {
        var agent = AgentFactory.CreatePlanAgent(modelRouter: null, offline: true);

        Assert.IsType<OfflineAgent>(agent);
    }

    [Fact]
    public void CreatePlanAgent_Returns_ModelRouterAgent_When_Online_And_Router_Provided()
    {
        var fakeRouter = new FakeModelRouter();
        var agent = AgentFactory.CreatePlanAgent(fakeRouter, offline: false);

        Assert.IsType<ModelRouterAgent>(agent);
        var routerAgent = (ModelRouterAgent)agent;
        Assert.Equal("nemotron", routerAgent.Model);
        Assert.Equal("PlanAgent", routerAgent.Name);
    }

    [Fact]
    public void CreateBuildAgent_Returns_OfflineAgent_When_Offline_True()
    {
        var agent = AgentFactory.CreateBuildAgent(modelRouter: null, offline: true);

        Assert.IsType<OfflineAgent>(agent);
    }

    [Fact]
    public void CreateBuildAgent_Returns_ModelRouterAgent_When_Online_And_Router_Provided()
    {
        var fakeRouter = new FakeModelRouter();
        var agent = AgentFactory.CreateBuildAgent(fakeRouter, offline: false);

        Assert.IsType<ModelRouterAgent>(agent);
        var routerAgent = (ModelRouterAgent)agent;
        Assert.Equal("nemotron", routerAgent.Model);
        Assert.Equal("BuildAgent", routerAgent.Name);
    }

    [Fact]
    public void CreateReviewAgent_Returns_OfflineAgent_When_Offline_True()
    {
        var agent = AgentFactory.CreateReviewAgent(modelRouter: null, offline: true);

        Assert.IsType<OfflineAgent>(agent);
    }

    [Fact]
    public void CreateReviewAgent_Returns_ModelRouterAgent_When_Online_And_Router_Provided()
    {
        var fakeRouter = new FakeModelRouter();
        var agent = AgentFactory.CreateReviewAgent(fakeRouter, offline: false);

        Assert.IsType<ModelRouterAgent>(agent);
        var routerAgent = (ModelRouterAgent)agent;
        Assert.Equal("nemotron", routerAgent.Model);
        Assert.Equal("ReviewAgent", routerAgent.Name);
    }

    [Fact]
    public void CreateVerifyAgent_Returns_OfflineAgent_When_Offline_True()
    {
        var agent = AgentFactory.CreateVerifyAgent(modelRouter: null, offline: true);

        Assert.IsType<OfflineAgent>(agent);
    }

    [Fact]
    public void CreateVerifyAgent_Returns_ModelRouterAgent_When_Online_And_Router_Provided()
    {
        var fakeRouter = new FakeModelRouter();
        var agent = AgentFactory.CreateVerifyAgent(fakeRouter, offline: false);

        Assert.IsType<ModelRouterAgent>(agent);
        var routerAgent = (ModelRouterAgent)agent;
        Assert.Equal("nemotron", routerAgent.Model);
        Assert.Equal("VerifyAgent", routerAgent.Name);
    }

    [Fact]
    public void CreateShipAgent_Returns_OfflineAgent_When_Offline_True()
    {
        var agent = AgentFactory.CreateShipAgent(modelRouter: null, offline: true);

        Assert.IsType<OfflineAgent>(agent);
    }

    [Fact]
    public void CreateShipAgent_Returns_ModelRouterAgent_When_Online_And_Router_Provided()
    {
        var fakeRouter = new FakeModelRouter();
        var agent = AgentFactory.CreateShipAgent(fakeRouter, offline: false);

        Assert.IsType<ModelRouterAgent>(agent);
        var routerAgent = (ModelRouterAgent)agent;
        Assert.Equal("nemotron", routerAgent.Model);
        Assert.Equal("ShipAgent", routerAgent.Name);
    }

    [Fact]
    public void CreateLearnAgent_Returns_OfflineAgent_When_Offline_True()
    {
        var agent = AgentFactory.CreateLearnAgent(modelRouter: null, offline: true);

        Assert.IsType<OfflineAgent>(agent);
    }

    [Fact]
    public void CreateLearnAgent_Returns_ModelRouterAgent_When_Online_And_Router_Provided()
    {
        var fakeRouter = new FakeModelRouter();
        var agent = AgentFactory.CreateLearnAgent(fakeRouter, offline: false);

        Assert.IsType<ModelRouterAgent>(agent);
        var routerAgent = (ModelRouterAgent)agent;
        Assert.Equal("nemotron", routerAgent.Model);
        Assert.Equal("LearnAgent", routerAgent.Name);
    }

    [Fact]
    public void All_Create_Methods_Return_OfflineAgent_When_Offline_True()
    {
        var agents = new IAgent[]
        {
            AgentFactory.CreateSpecAgent(null, true),
            AgentFactory.CreatePlanAgent(null, true),
            AgentFactory.CreateBuildAgent(null, true),
            AgentFactory.CreateReviewAgent(null, true),
            AgentFactory.CreateVerifyAgent(null, true),
            AgentFactory.CreateShipAgent(null, true),
            AgentFactory.CreateLearnAgent(null, true)
        };

        Assert.All(agents, a => Assert.IsType<OfflineAgent>(a));
    }

    [Fact]
    public void All_Create_Methods_Return_ModelRouterAgent_When_Online_And_Router_Provided()
    {
        var fakeRouter = new FakeModelRouter();
        var agents = new IAgent[]
        {
            AgentFactory.CreateSpecAgent(fakeRouter, false),
            AgentFactory.CreatePlanAgent(fakeRouter, false),
            AgentFactory.CreateBuildAgent(fakeRouter, false),
            AgentFactory.CreateReviewAgent(fakeRouter, false),
            AgentFactory.CreateVerifyAgent(fakeRouter, false),
            AgentFactory.CreateShipAgent(fakeRouter, false),
            AgentFactory.CreateLearnAgent(fakeRouter, false)
        };

        Assert.All(agents, a => Assert.IsType<ModelRouterAgent>(a));
    }

    private sealed class FakeModelRouter : IModelRouter
    {
        public Task<string> CompleteAsync(string model, string systemPrompt, string userPrompt, CancellationToken ct = default)
            => Task.FromResult("fake response");

        public Task<T> CompleteStructuredAsync<T>(string model, string systemPrompt, string userPrompt, CancellationToken ct = default) where T : class
            => Task.FromResult<T>(null!);

        public IReadOnlyList<string> AvailableModels => Array.Empty<string>();
    }
}