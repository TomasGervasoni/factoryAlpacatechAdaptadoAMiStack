namespace Factory.Agents.Tests;

using Factory.Agents;
using Factory.Core.Abstractions;
using Factory.Core.Models;
using System.Text.Json;

public sealed class OfflineAgentTests
{
    private readonly OfflineAgent _agent = new();

    [Fact]
    public void Name_Is_Offline()
    {
        Assert.Equal("offline", _agent.Name);
    }

    [Fact]
    public void Model_Is_Offline()
    {
        Assert.Equal("offline", _agent.Model);
    }

    [Fact]
    public async Task ExecuteAsync_Returns_Deterministic_Spec_Response()
    {
        var context = new Dictionary<string, object>
        {
            ["feature_id"] = "TEST-123",
            ["run_id"] = "run-001"
        };

        var result = await _agent.ExecuteAsync("Generate specification for SpecAgent", context);

        Assert.Contains("Specification for TEST-123", result);
        Assert.Contains("AC-01", result);
        Assert.Contains("AC-02", result);
        Assert.Contains("AC-03", result);
        Assert.Contains("Source: offline", result);
        Assert.Contains("Deterministic", result);
    }

    [Fact]
    public async Task ExecuteAsync_Returns_Deterministic_Plan_Response()
    {
        var context = new Dictionary<string, object>
        {
            ["feature_id"] = "TEST-456",
            ["run_id"] = "run-002"
        };

        var result = await _agent.ExecuteAsync("Create implementation plan for PlanAgent", context);

        Assert.Contains("Implementation Plan for TEST-456", result);
        Assert.Contains("TASK-001", result);
        Assert.Contains("TASK-002", result);
        Assert.Contains("TASK-003", result);
        Assert.Contains("Traceability", result);
        Assert.Contains("Source: offline", result);
    }

    [Fact]
    public async Task ExecuteAsync_Returns_Deterministic_Review_Response()
    {
        var context = new Dictionary<string, object>
        {
            ["feature_id"] = "TEST-789",
            ["run_id"] = "run-003"
        };

        var result = await _agent.ExecuteAsync("Review the diff for correctness", context);

        Assert.Contains("finding-offline-001", result);
        Assert.Contains("Missing null check", result);
        Assert.Contains("Concern", result);
        Assert.Contains("Correctness", result);
    }

    [Fact]
    public async Task ExecuteAsync_Returns_Deterministic_Task_Implementation_Response()
    {
        var context = new Dictionary<string, object>
        {
            ["feature_id"] = "TEST-999",
            ["run_id"] = "run-004"
        };

        var result = await _agent.ExecuteAsync("Implement the task", context);

        Assert.Contains("ProcessData", result);
        Assert.Contains("ArgumentNullException", result);
    }

    [Fact]
    public async Task ExecuteAsync_Returns_Generic_Response_For_Unknown_Prompt()
    {
        var context = new Dictionary<string, object>
        {
            ["feature_id"] = "UNKNOWN",
            ["run_id"] = "run-999"
        };

        var result = await _agent.ExecuteAsync("Some random prompt", context);

        Assert.Contains("Offline response for UNKNOWN", result);
        Assert.Contains("run-999", result);
    }

    [Fact]
    public async Task ExecuteStructuredAsync_Returns_Deserialized_Object_For_Spec_Prompt()
    {
        var context = new Dictionary<string, object>
        {
            ["feature_id"] = "FEAT-001",
            ["run_id"] = "run-spec"
        };

        var result = await _agent.ExecuteStructuredAsync<SpecResponse>(
            "Generate SpecAgentOutput with spec.md criteria.json context.json",
            context);

        Assert.NotNull(result);
        Assert.Contains("FEAT-001", result.SpecMarkdown);
        Assert.Contains("AC-01", result.SpecMarkdown);
        Assert.NotNull(result.Criteria);
        Assert.Equal(3, result.Criteria.Criteria.Count);
        Assert.NotNull(result.Context);
        var sourceValue = result.Context.Data.TryGetValue("source", out var val) ? val?.ToString() : null;
        Assert.Equal("offline", sourceValue);
    }

    [Fact]
    public async Task ExecuteStructuredAsync_Returns_Deserialized_Object_For_Plan_Prompt()
    {
        var context = new Dictionary<string, object>
        {
            ["feature_id"] = "FEAT-002",
            ["run_id"] = "run-plan"
        };

        var result = await _agent.ExecuteStructuredAsync<PlanResponse>(
            "Generate PlanAgentOutput with plan.md tasks.json traceability.json",
            context);

        Assert.NotNull(result);
        Assert.Contains("Implementation Plan for FEAT-002", result.PlanMarkdown);
        Assert.NotNull(result.Tasks);
        Assert.Equal(3, result.Tasks.Count);
        Assert.Equal("TASK-001", result.Tasks[0].Id);
        Assert.Equal("TASK-002", result.Tasks[1].Id);
        Assert.Equal("TASK-003", result.Tasks[2].Id);
        Assert.NotNull(result.Traceability);
        Assert.Equal(3, result.Traceability.Count);
    }

    [Fact]
    public async Task ExecuteAsync_Is_Deterministic_Same_Input_Same_Output()
    {
        var context = new Dictionary<string, object>
        {
            ["feature_id"] = "DETERMINISTIC-TEST",
            ["run_id"] = "run-same"
        };

        var result1 = await _agent.ExecuteAsync("Generate specification for SpecAgent", context);
        var result2 = await _agent.ExecuteAsync("Generate specification for SpecAgent", context);

        Assert.Equal(result1, result2);
    }

    [Fact]
    public async Task ExecuteStructuredAsync_Is_Deterministic_Same_Input_Same_Output()
    {
        var context = new Dictionary<string, object>
        {
            ["feature_id"] = "DETERMINISTIC-TEST",
            ["run_id"] = "run-same"
        };

        var result1 = await _agent.ExecuteStructuredAsync<SpecResponse>(
            "Generate SpecAgentOutput with spec.md criteria.json context.json", context);
        var result2 = await _agent.ExecuteStructuredAsync<SpecResponse>(
            "Generate SpecAgentOutput with spec.md criteria.json context.json", context);

        Assert.Equal(JsonSerializer.Serialize(result1), JsonSerializer.Serialize(result2));
    }

    // Simple DTOs for testing structured deserialization
    private sealed class SpecResponse
    {
        public string SpecMarkdown { get; set; } = "";
        public CriteriaWrapper Criteria { get; set; } = new();
        public ContextDto Context { get; set; } = new();
    }

    private sealed class CriteriaWrapper
    {
        public string FeatureId { get; set; } = "";
        public List<CriterionDto> Criteria { get; set; } = new();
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
}