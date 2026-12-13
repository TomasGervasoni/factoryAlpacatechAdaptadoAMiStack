namespace Factory.Agents.Tests;

using Factory.Agents;
using Factory.Core.Abstractions;
using Xunit;

public sealed class ModelRouterAgentSystemPromptTests
{
    [Fact]
    public async Task SystemPrompt_UsesContextSystemPrompt()
    {
        var fakeRouter = new CapturingModelRouter();
        var agent = new ModelRouterAgent(fakeRouter, "test-model", "TestAgent");

        var context = new Dictionary<string, object>
        {
            ["system_prompt"] = "REGLAS X",
            ["feature_id"] = "F1",
            ["run_id"] = "run-123"
        };

        await agent.ExecuteAsync("test prompt", context);

        Assert.NotNull(fakeRouter.LastSystemPrompt);
        Assert.Contains("REGLAS X", fakeRouter.LastSystemPrompt);
        Assert.Contains("F1", fakeRouter.LastSystemPrompt);
        Assert.Contains("run-123", fakeRouter.LastSystemPrompt);
        Assert.Contains("TestAgent", fakeRouter.LastSystemPrompt);
    }

    [Fact]
    public async Task SystemPrompt_WithoutKey_KeepsOldBehavior()
    {
        var fakeRouter = new CapturingModelRouter();
        var agent = new ModelRouterAgent(fakeRouter, "test-model", "TestAgent");

        var context = new Dictionary<string, object>
        {
            ["feature_id"] = "F1",
            ["run_id"] = "run-123"
        };

        await agent.ExecuteAsync("test prompt", context);

        Assert.NotNull(fakeRouter.LastSystemPrompt);
        Assert.DoesNotContain("REGLAS X", fakeRouter.LastSystemPrompt);
        Assert.Contains("F1", fakeRouter.LastSystemPrompt);
        Assert.Contains("run-123", fakeRouter.LastSystemPrompt);
        Assert.Contains("TestAgent", fakeRouter.LastSystemPrompt);
    }

    [Fact]
    public async Task SystemPrompt_EmptyStringSystemPrompt_KeepsOldBehavior()
    {
        var fakeRouter = new CapturingModelRouter();
        var agent = new ModelRouterAgent(fakeRouter, "test-model", "TestAgent");

        var context = new Dictionary<string, object>
        {
            ["system_prompt"] = "",
            ["feature_id"] = "F1",
            ["run_id"] = "run-123"
        };

        await agent.ExecuteAsync("test prompt", context);

        Assert.NotNull(fakeRouter.LastSystemPrompt);
        Assert.DoesNotContain("REGLAS X", fakeRouter.LastSystemPrompt);
        Assert.Contains("F1", fakeRouter.LastSystemPrompt);
        Assert.Contains("run-123", fakeRouter.LastSystemPrompt);
        Assert.Contains("TestAgent", fakeRouter.LastSystemPrompt);
    }

    private sealed class CapturingModelRouter : IModelRouter
    {
        public string? LastSystemPrompt { get; private set; }
        public string? LastUserPrompt { get; private set; }
        public string? LastModel { get; private set; }

        public Task<string> CompleteAsync(string model, string systemPrompt, string userPrompt, CancellationToken ct = default)
        {
            LastModel = model;
            LastSystemPrompt = systemPrompt;
            LastUserPrompt = userPrompt;
            return Task.FromResult("fake response");
        }

        public Task<T> CompleteStructuredAsync<T>(string model, string systemPrompt, string userPrompt, CancellationToken ct = default) where T : class
        {
            LastModel = model;
            LastSystemPrompt = systemPrompt;
            LastUserPrompt = userPrompt;
            return Task.FromResult(default(T)!);
        }

        public IReadOnlyList<string> AvailableModels => new[] { "test-model" };
    }
}