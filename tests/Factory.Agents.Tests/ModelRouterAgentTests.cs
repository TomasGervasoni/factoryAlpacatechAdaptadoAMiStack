namespace Factory.Agents.Tests;

using Factory.Agents;
using Factory.Core.Abstractions;
using Factory.Core.Models;
using System.Text.Json;

public sealed class ModelRouterAgentTests
{
    [Fact]
    public void Constructor_Sets_Name_And_Model()
    {
        var fakeRouter = new FakeModelRouter();
        var agent = new ModelRouterAgent(fakeRouter, "test-model", "TestAgent");

        Assert.Equal("TestAgent", agent.Name);
        Assert.Equal("test-model", agent.Model);
    }

    [Fact]
    public async Task ExecuteAsync_Calls_Router_With_Correct_Parameters()
    {
        var fakeRouter = new FakeModelRouter();
        var agent = new ModelRouterAgent(fakeRouter, "nemotron", "SpecAgent");

        var context = new Dictionary<string, object>
        {
            ["feature_id"] = "FEAT-123",
            ["run_id"] = "run-456"
        };

        var result = await agent.ExecuteAsync("Generate spec", context);

        Assert.Equal("fake response", result);
        Assert.Contains("nemotron", fakeRouter.LastCall?.Model);
        Assert.Contains("SpecAgent", fakeRouter.LastCall?.SystemPrompt);
        Assert.Contains("FEAT-123", fakeRouter.LastCall?.SystemPrompt);
        Assert.Contains("run-456", fakeRouter.LastCall?.SystemPrompt);
        Assert.Equal("Generate spec", fakeRouter.LastCall?.UserPrompt);
    }

    [Fact]
    public async Task ExecuteAsync_Passes_Cancellation_Token()
    {
        var fakeRouter = new FakeModelRouter();
        var agent = new ModelRouterAgent(fakeRouter, "test-model", "TestAgent");

        using var cts = new CancellationTokenSource();
        await agent.ExecuteAsync("test prompt", new Dictionary<string, object>(), cts.Token);

        Assert.Equal(cts.Token, fakeRouter.LastCancellationToken);
    }

    [Fact]
    public async Task ExecuteStructuredAsync_Calls_Router_With_JSON_Prompt()
    {
        var fakeRouter = new FakeModelRouter
        {
            StructuredResponse = new SpecResponse
            {
                SpecMarkdown = "# Test Spec",
                Criteria = new List<CriterionDto>
                {
                    new() { Id = "AC-01", Description = "Test", Script = "echo", Type = "Unit", TimeoutSeconds = 10 }
                },
                Context = new ContextDto { Data = new Dictionary<string, object> { ["source"] = "test" } }
            }
        };

        var agent = new ModelRouterAgent(fakeRouter, "nemotron", "SpecAgent");

        var result = await agent.ExecuteStructuredAsync<SpecResponse>(
            "Generate spec with spec.md criteria.json context.json",
            new Dictionary<string, object> { ["feature_id"] = "TEST", ["run_id"] = "run-1" });

        Assert.NotNull(result);
        Assert.Equal("# Test Spec", result.SpecMarkdown);
        Assert.Contains("Return ONLY valid JSON", fakeRouter.LastCall?.UserPrompt);
    }

    [Fact]
    public async Task ExecuteStructuredAsync_Returns_Deserialized_Object()
    {
        var expectedOutput = new PlanResponse
        {
            PlanMarkdown = "# Plan",
            Tasks = new List<TaskDto>
            {
                new() { Id = "TASK-001", Title = "Task 1", Type = "Implementation", Files = new List<string> { "file1.cs" }, TestFilter = "Test", DependsOn = new List<string>(), EstimatedEffort = "M", Context = new Dictionary<string, object>() }
            },
            Traceability = new List<TraceDto>
            {
                new() { CriterionId = "AC-01", TaskIds = new List<string> { "TASK-001" } }
            }
        };

        var fakeRouter = new FakeModelRouter { StructuredResponse = expectedOutput };
        var agent = new ModelRouterAgent(fakeRouter, "test-model", "PlanAgent");

        var result = await agent.ExecuteStructuredAsync<PlanResponse>(
            "Generate plan with plan.md tasks.json traceability.json",
            new Dictionary<string, object>());

        Assert.NotNull(result);
        Assert.Equal(expectedOutput.PlanMarkdown, result.PlanMarkdown);
        Assert.Single(result.Tasks);
        Assert.Equal("TASK-001", result.Tasks[0].Id);
    }

    [Fact]
    public async Task ExecuteAsync_Uses_AgentName_In_System_Prompt()
    {
        var fakeRouter = new FakeModelRouter();
        var agent = new ModelRouterAgent(fakeRouter, "test-model", "CustomAgentName");

        await agent.ExecuteAsync("test", new Dictionary<string, object> { ["feature_id"] = "F1", ["run_id"] = "R1" });

        Assert.Contains("CustomAgentName", fakeRouter.LastCall?.SystemPrompt);
    }

    [Fact]
    public async Task ExecuteAsync_Uses_Model_Name_In_Router_Call()
    {
        var fakeRouter = new FakeModelRouter();
        var agent = new ModelRouterAgent(fakeRouter, "custom-model-name", "TestAgent");

        await agent.ExecuteAsync("test", new Dictionary<string, object>());

        Assert.Equal("custom-model-name", fakeRouter.LastCall?.Model);
    }

    // Simple DTOs for testing structured deserialization
    private sealed class SpecResponse
    {
        public string SpecMarkdown { get; set; } = "";
        public List<CriterionDto> Criteria { get; set; } = new();
        public ContextDto Context { get; set; } = new();
    }

    private sealed class CriterionDto
    {
        public string Id { get; set; } = "";
        public string Description { get; set; } = "";
        public string Script { get; set; } = "";
        public string Type { get; set; } = "";
        public int TimeoutSeconds { get; set; }
    }

    private sealed class ContextDto
    {
        public Dictionary<string, object> Data { get; set; } = new();
    }

    private sealed class PlanResponse
    {
        public string PlanMarkdown { get; set; } = "";
        public List<TaskDto> Tasks { get; set; } = new();
        public List<TraceDto> Traceability { get; set; } = new();
    }

    private sealed class TaskDto
    {
        public string Id { get; set; } = "";
        public string Title { get; set; } = "";
        public string Type { get; set; } = "";
        public List<string> Files { get; set; } = new();
        public string TestFilter { get; set; } = "";
        public List<string> DependsOn { get; set; } = new();
        public string EstimatedEffort { get; set; } = "";
        public Dictionary<string, object> Context { get; set; } = new();
    }

    private sealed class TraceDto
    {
        public string CriterionId { get; set; } = "";
        public List<string> TaskIds { get; set; } = new();
    }

    private sealed class FakeModelRouter : IModelRouter
    {
        public RouterCallInfo? LastCall { get; private set; }
        public CancellationToken LastCancellationToken { get; private set; }
        public object? StructuredResponse { get; set; }

        public Task<string> CompleteAsync(string model, string systemPrompt, string userPrompt, CancellationToken ct = default)
        {
            LastCall = new RouterCallInfo { Model = model, SystemPrompt = systemPrompt, UserPrompt = userPrompt };
            LastCancellationToken = ct;
            return Task.FromResult("fake response");
        }

        public Task<T> CompleteStructuredAsync<T>(string model, string systemPrompt, string userPrompt, CancellationToken ct = default) where T : class
        {
            LastCall = new RouterCallInfo { Model = model, SystemPrompt = systemPrompt, UserPrompt = userPrompt };
            LastCancellationToken = ct;
            return Task.FromResult((T)StructuredResponse!);
        }

        public IReadOnlyList<string> AvailableModels => new[] { "test-model" };
    }

    public sealed class RouterCallInfo
    {
        public string Model { get; set; } = "";
        public string SystemPrompt { get; set; } = "";
        public string UserPrompt { get; set; } = "";
    }
}