namespace Factory.Core.Services;

using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Factory.Core.Abstractions;
using Microsoft.Extensions.Configuration;

/// <summary>
/// HTTP-only model router. It intentionally does not wrap codex/claude/opencode CLIs:
/// every agent call is a direct API request configured in factory.json.
/// </summary>
public sealed class ModelRouter : IModelRouter
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly HttpClient _httpClient;
    private readonly Dictionary<string, ModelConfig> _models;

    public ModelRouter(IConfiguration configuration)
        : this(configuration, new HttpClient { Timeout = TimeSpan.FromMinutes(5) })
    {
    }

    public ModelRouter(IConfiguration configuration, HttpClient httpClient)
    {
        _httpClient = httpClient;
        _models = LoadModels(configuration);
    }

    public IReadOnlyList<string> AvailableModels => _models.Keys.ToArray();

    public async Task<string> CompleteAsync(string model, string systemPrompt, string userPrompt, CancellationToken ct = default)
    {
        if (!_models.TryGetValue(model, out var config))
        {
            throw new ArgumentException(
                $"Model '{model}' is not configured. Available models: {string.Join(", ", _models.Keys)}");
        }

        if (string.IsNullOrWhiteSpace(config.ApiKey) && !config.Provider.Equals("ollama", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"Model '{model}' has no API key. Set {config.ApiKeyEnv} or configure Models:{model}:ApiKey.");
        }

        using var request = BuildRequest(config, systemPrompt, userPrompt);
        using var response = await _httpClient.SendAsync(request, ct);

        if (!response.IsSuccessStatusCode)
        {
            var error = await response.Content.ReadAsStringAsync(ct);
            throw new HttpRequestException(
                $"Model '{model}' returned {(int)response.StatusCode}: {Truncate(error, 800)}");
        }

        using var document = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
        return ExtractContent(config.Provider, document.RootElement);
    }

    public async Task<T> CompleteStructuredAsync<T>(string model, string systemPrompt, string userPrompt, CancellationToken ct = default)
        where T : class
    {
        var jsonPrompt = $"{userPrompt}\n\nReturn ONLY valid JSON. No markdown fences, no prose.";
        var response = await CompleteAsync(model, systemPrompt, jsonPrompt, ct);
        var json = ExtractJsonObject(response);
        return JsonSerializer.Deserialize<T>(json, JsonOptions)
               ?? throw new JsonException($"Model '{model}' returned an empty JSON payload");
    }

    private static Dictionary<string, ModelConfig> LoadModels(IConfiguration configuration)
    {
        var models = new Dictionary<string, ModelConfig>(StringComparer.OrdinalIgnoreCase);
        var section = configuration.GetSection("Models");

        foreach (var child in section.GetChildren())
        {
            var config = child.Get<ModelConfig>() ?? new ModelConfig();
            if (string.IsNullOrWhiteSpace(config.Model))
            {
                continue;
            }

            config.ApiKey = ResolveApiKey(config);
            models[child.Key] = config;
        }

        if (models.Count > 0)
        {
            return models;
        }

        return new Dictionary<string, ModelConfig>(StringComparer.OrdinalIgnoreCase)
        {
            ["nemotron"] = new()
            {
                Provider = "nvidia",
                Model = "nvidia/llama-3.3-nemotron-super-49b-v1.5",
                Endpoint = "https://integrate.api.nvidia.com/v1/chat/completions",
                ApiKeyEnv = "NVIDIA_API_KEY",
                ApiKey = Environment.GetEnvironmentVariable("NVIDIA_API_KEY") ?? ""
            },
            ["claude"] = new()
            {
                Provider = "anthropic",
                Model = "claude-sonnet-4-5",
                Endpoint = "https://api.anthropic.com/v1/messages",
                ApiKeyEnv = "ANTHROPIC_API_KEY",
                ApiKey = Environment.GetEnvironmentVariable("ANTHROPIC_API_KEY") ?? ""
            },
            ["codex"] = new()
            {
                Provider = "openai",
                Model = "gpt-5-codex",
                Endpoint = "https://api.openai.com/v1/chat/completions",
                ApiKeyEnv = "OPENAI_API_KEY",
                ApiKey = Environment.GetEnvironmentVariable("OPENAI_API_KEY") ?? ""
            },
            ["ollama"] = new()
            {
                Provider = "ollama",
                Model = "nemotron3:latest",
                Endpoint = "http://localhost:11434/v1/chat/completions",
                ApiKey = "ollama"
            }
        };
    }

    private static string ResolveApiKey(ModelConfig config)
    {
        if (!string.IsNullOrWhiteSpace(config.ApiKey))
        {
            return config.ApiKey;
        }

        return string.IsNullOrWhiteSpace(config.ApiKeyEnv)
            ? ""
            : Environment.GetEnvironmentVariable(config.ApiKeyEnv) ?? "";
    }

    private static HttpRequestMessage BuildRequest(ModelConfig config, string systemPrompt, string userPrompt)
    {
        var endpoint = config.Endpoint;
        object payload;
        var request = new HttpRequestMessage(HttpMethod.Post, endpoint);

        if (config.Provider.Equals("anthropic", StringComparison.OrdinalIgnoreCase))
        {
            payload = new
            {
                model = config.Model,
                max_tokens = config.MaxTokens,
                temperature = config.Temperature,
                system = systemPrompt,
                messages = new[] { new { role = "user", content = userPrompt } }
            };

            request.Headers.Add("x-api-key", config.ApiKey);
            request.Headers.Add("anthropic-version", "2023-06-01");
        }
        else
        {
            payload = new
            {
                model = config.Model,
                messages = new[]
                {
                    new { role = "system", content = systemPrompt },
                    new { role = "user", content = userPrompt }
                },
                temperature = config.Temperature,
                max_tokens = config.MaxTokens
            };

            if (!config.Provider.Equals("ollama", StringComparison.OrdinalIgnoreCase))
            {
                request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", config.ApiKey);
            }
        }

        request.Content = JsonContent.Create(payload);
        return request;
    }

    private static string ExtractContent(string provider, JsonElement root)
    {
        if (provider.Equals("anthropic", StringComparison.OrdinalIgnoreCase))
        {
            if (root.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.Array)
            {
                foreach (var block in content.EnumerateArray())
                {
                    if (block.TryGetProperty("text", out var text) && text.ValueKind == JsonValueKind.String)
                    {
                        return text.GetString() ?? "";
                    }
                }
            }

            throw new JsonException("Anthropic response did not contain content[].text");
        }

        if (root.TryGetProperty("choices", out var choices) && choices.ValueKind == JsonValueKind.Array)
        {
            foreach (var choice in choices.EnumerateArray())
            {
                if (choice.TryGetProperty("message", out var message) &&
                    message.TryGetProperty("content", out var content) &&
                    content.ValueKind == JsonValueKind.String)
                {
                    return content.GetString() ?? "";
                }
            }
        }

        throw new JsonException("OpenAI-compatible response did not contain choices[].message.content");
    }

    private static string ExtractJsonObject(string response)
    {
        var trimmed = response.Trim();
        if (trimmed.StartsWith("```", StringComparison.Ordinal))
        {
            var firstNewLine = trimmed.IndexOf('\n');
            var lastFence = trimmed.LastIndexOf("```", StringComparison.Ordinal);
            if (firstNewLine >= 0 && lastFence > firstNewLine)
            {
                trimmed = trimmed[(firstNewLine + 1)..lastFence].Trim();
            }
        }

        var start = trimmed.IndexOf('{');
        var end = trimmed.LastIndexOf('}');
        if (start < 0 || end <= start)
        {
            throw new JsonException($"Model response did not contain a JSON object: {Truncate(response, 300)}");
        }

        return trimmed[start..(end + 1)];
    }

    private static string Truncate(string value, int max) => value.Length <= max ? value : value[..max] + "…";

    public sealed class ModelConfig
    {
        public string Provider { get; set; } = "openai";
        public string Model { get; set; } = "";
        public string Endpoint { get; set; } = "";
        public string ApiKey { get; set; } = "";
        public string ApiKeyEnv { get; set; } = "";
        public int MaxTokens { get; set; } = 8192;
        public double Temperature { get; set; } = 0.1;
    }
}
