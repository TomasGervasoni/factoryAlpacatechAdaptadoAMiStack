namespace Factory.Core.Abstractions;

using System.Threading.Tasks;

public interface IAgent
{
    string Name { get; }
    string Model { get; }
    Task<string> ExecuteAsync(string prompt, Dictionary<string, object> context, CancellationToken ct = default);
    Task<T> ExecuteStructuredAsync<T>(string prompt, Dictionary<string, object> context, CancellationToken ct = default) where T : class;
}

public interface IModelRouter
{
    Task<string> CompleteAsync(string model, string systemPrompt, string userPrompt, CancellationToken ct = default);
    Task<T> CompleteStructuredAsync<T>(string model, string systemPrompt, string userPrompt, CancellationToken ct = default) where T : class;
    IReadOnlyList<string> AvailableModels { get; }
}