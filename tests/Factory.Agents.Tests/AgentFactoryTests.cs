namespace Factory.Agents.Tests;

using Factory.Core.Abstractions;
using Factory.Core.Services;

public sealed class AgentFactoryTests
{
    [Fact]
    public void CreateSpecAgent_Returns_OfflineAgent_When_Offline_True()
    {
        var agent = Factory.Agents.AgentFactory.CreateSpecAgent(modelRouter: null, offline: true);

        Assert.IsType<OfflineAgent>(agent);
        Assert.Equal("offline", agent.Name);
        Assert.Equal("offline", agent.Model);
    }

    [Fact]
    public void CreateSpecAgent_Returns_OfflineAgent_When_ModelRouter_Null()
    {
        var agent = Factory.Agents.AgentFactory.CreateSpecAgent(modelRouter: null, offline: false);

        Assert.IsType<OfflineAgent>(agent);
    }

    [Fact]
    public void CreateSpecAgent_Returns_ModelRouterAgent_When_Online_And_Router_Provided()
    {
        var fakeRouter = new FakeModelRouter();
        var agent = Factory.Agents.AgentFactory.CreateSpecAgent(fakeRouter, offline: false);

        Assert.IsType<ModelRouterAgent>(agent);
        var routerAgent = (ModelRouterAgent)agent;
        Assert.Equal("nemotron", routerAgent.Model);
        Assert.Equal("SpecAgent", routerAgent.Name);
    }

    [Fact]
    public void CreatePlanAgent_Returns_OfflineAgent_When_Offline_True()
    {
        var agent = Factory.Agents.AgentFactory.CreatePlanAgent(modelRouter: null, offline: true);

        Assert.IsType<OfflineAgent>(agent);
    }

    [Fact]
    public void CreatePlanAgent_Returns_ModelRouterAgent_When_Online_And_Router_Provided()
    {
        var fakeRouter = new FakeModelRouter();
        var agent = Factory.Agents.AgentFactory.CreatePlanAgent(fakeRouter, offline: false);

        Assert.IsType<ModelRouterAgent>(agent);
        var routerAgent = (ModelRouterAgent)agent;
        Assert.Equal("nemotron", routerAgent.Model);
        Assert.Equal("PlanAgent", routerAgent.Name);
    }

    [Fact]
    public void CreateBuildAgent_Returns_OfflineAgent_When_Offline_True()
    {
        var agent = Factory.Agents.AgentFactory.CreateBuildAgent(modelRouter: null, offline: true);

        Assert.IsType<OfflineAgent>(agent);
    }

    [Fact]
    public void CreateBuildAgent_Returns_ModelRouterAgent_When_Online_And_Router_Provided()
    {
        var fakeRouter = new FakeModelRouter();
        var agent = Factory.Agents.AgentFactory.CreateBuildAgent(fakeRouter, offline: false);

        Assert.IsType<ModelRouterAgent>(agent);
        var routerAgent = (ModelRouterAgent)agent;
        Assert.Equal("nemotron", routerAgent.Model);
        Assert.Equal("BuildAgent", routerAgent.Name);
    }

    [Fact]
    public void CreateReviewAgent_Returns_OfflineAgent_When_Offline_True()
    {
        var agent = Factory.Agents.AgentFactory.CreateReviewAgent(modelRouter: null, offline: true);

        Assert.IsType<OfflineAgent>(agent);
    }

    [Fact]
    public void CreateReviewAgent_Returns_ModelRouterAgent_When_Online_And_Router_Provided()
    {
        var fakeRouter = new FakeModelRouter();
        var agent = Factory.Agents.AgentFactory.CreateReviewAgent(fakeRouter, offline: false);

        Assert.IsType<ModelRouterAgent>(agent);
        var routerAgent = (ModelRouterAgent)agent;
        Assert.Equal("nemotron", routerAgent.Model);
        Assert.Equal("ReviewAgent", routerAgent.Name);
    }

    [Fact]
    public void CreateVerifyAgent_Returns_OfflineAgent_When_Offline_True()
    {
        var agent = Factory.Agents.AgentFactory.CreateVerifyAgent(modelRouter: null, offline: true);

        Assert.IsType<OfflineAgent>(agent);
    }

    [Fact]
    public void CreateVerifyAgent_Returns_ModelRouterAgent_When_Online_And_Router_Provided()
    {
        var fakeRouter = new FakeModelRouter();
        var agent = Factory.Agents.AgentFactory.CreateVerifyAgent(fakeRouter, offline: false);

        Assert.IsType<ModelRouterAgent>(agent);
        var routerAgent = (ModelRouterAgent)agent;
        Assert.Equal("nemotron", routerAgent.Model);
        Assert.Equal("VerifyAgent", routerAgent.Name);
    }

    [Fact]
    public void CreateShipAgent_Returns_OfflineAgent_When_Offline_True()
    {
        var agent = Factory.Agents.AgentFactory.CreateShipAgent(modelRouter: null, offline: true);

        Assert.IsType<OfflineAgent>(agent);
    }

    [Fact]
    public void CreateShipAgent_Returns_ModelRouterAgent_When_Online_And_Router_Provided()
    {
        var fakeRouter = new FakeModelRouter();
        var agent = Factory.Agents.AgentFactory.CreateShipAgent(fakeRouter, offline: false);

        Assert.IsType<ModelRouterAgent>(agent);
        var routerAgent = (ModelRouterAgent)agent;
        Assert.Equal("nemotron", routerAgent.Model);
        Assert.Equal("ShipAgent", routerAgent.Name);
    }

    [Fact]
    public void CreateLearnAgent_Returns_OfflineAgent_When_Offline_True()
    {
        var agent = Factory.Agents.AgentFactory.CreateLearnAgent(modelRouter: null, offline: true);

        Assert.IsType<OfflineAgent>(agent);
    }

    [Fact]
    public void CreateLearnAgent_Returns_ModelRouterAgent_When_Online_And_Router_Provided()
    {
        var fakeRouter = new FakeModelRouter();
        var agent = Factory.Agents.AgentFactory.CreateLearnAgent(fakeRouter, offline: false);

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
            Factory.Agents.AgentFactory.CreateSpecAgent(null, true),
            Factory.Agents.AgentFactory.CreatePlanAgent(null, true),
            Factory.Agents.AgentFactory.CreateBuildAgent(null, true),
            Factory.Agents.AgentFactory.CreateReviewAgent(null, true),
            Factory.Agents.AgentFactory.CreateVerifyAgent(null, true),
            Factory.Agents.AgentFactory.CreateShipAgent(null, true),
            Factory.Agents.AgentFactory.CreateLearnAgent(null, true)
        };

        Assert.All(agents, a => Assert.IsType<OfflineAgent>(a));
    }

    [Fact]
    public void All_Create_Methods_Return_ModelRouterAgent_When_Online_And_Router_Provided()
    {
        var fakeRouter = new FakeModelRouter();
        var agents = new IAgent[]
        {
            Factory.Agents.AgentFactory.CreateSpecAgent(fakeRouter, false),
            Factory.Agents.AgentFactory.CreatePlanAgent(fakeRouter, false),
            Factory.Agents.AgentFactory.CreateBuildAgent(fakeRouter, false),
            Factory.Agents.AgentFactory.CreateReviewAgent(fakeRouter, false),
            Factory.Agents.AgentFactory.CreateVerifyAgent(fakeRouter, false),
            Factory.Agents.AgentFactory.CreateShipAgent(fakeRouter, false),
            Factory.Agents.AgentFactory.CreateLearnAgent(fakeRouter, false)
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