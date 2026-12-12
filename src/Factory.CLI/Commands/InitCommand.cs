namespace Factory.CLI.Commands;

using System.ComponentModel;

using Factory.Core.Abstractions;
using Factory.Core.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Spectre.Console;
using Spectre.Console.Cli;

public sealed class InitSettings : BaseSettings
{
    [CommandOption("--force")]
    [Description("Force re-initialization even if already initialized")]
    public bool Force { get; set; }
}

public sealed class InitCommand : BaseCommand<InitSettings>
{
    public InitCommand() : base() { }

    public override int Execute(CommandContext context, InitSettings settings)
    {
        return ExecuteInternal(settings, _services);
    }

    internal int ExecuteInternal(InitSettings settings, IServiceProvider services)
    {
        var logger = services.GetRequiredService<ILogger<InitCommand>>();
        // Base path is the parent of DataPath, or current directory if DataPath not specified
        var dataPath = settings.DataPath ?? Path.Combine(AppContext.BaseDirectory, "data");
        var basePath = Path.GetDirectoryName(dataPath) ?? AppContext.BaseDirectory;
        var factoryJsonPath = Path.Combine(basePath, "factory.json");
        var docsFactoryPath = Path.Combine(basePath, "docs", "factory");

        try
        {
            // Create data directory
            var runsPath = Path.Combine(dataPath, "runs");
            Directory.CreateDirectory(runsPath);

            // Create docs/factory directory
            Directory.CreateDirectory(docsFactoryPath);

            // Create factory.json if it doesn't exist or force is set
            if (settings.Force || !File.Exists(factoryJsonPath))
            {
                var factoryJson = $$"""
                {
                  "version": "1.0.0",
                  "dataPath": "{{dataPath.Replace("\\", "\\\\")}}",
                  "models": {
                    "nemotron": {
                      "provider": "nvidia",
                      "model": "nvidia/llama-3.3-nemotron-super-49b-v1.5",
                      "endpoint": "https://integrate.api.nvidia.com/v1/chat/completions",
                      "apiKeyEnv": "NVIDIA_API_KEY",
                      "maxTokens": 8192,
                      "temperature": 0.1
                    },
                    "claude": {
                      "provider": "anthropic",
                      "model": "claude-sonnet-4-5",
                      "endpoint": "https://api.anthropic.com/v1/messages",
                      "apiKeyEnv": "ANTHROPIC_API_KEY",
                      "maxTokens": 8192,
                      "temperature": 0.1
                    },
                    "codex": {
                      "provider": "openai",
                      "model": "gpt-5-codex",
                      "endpoint": "https://api.openai.com/v1/chat/completions",
                      "apiKeyEnv": "OPENAI_API_KEY",
                      "maxTokens": 8192,
                      "temperature": 0.1
                    },
                    "ollama": {
                      "provider": "ollama",
                      "model": "nemotron3:latest",
                      "endpoint": "http://localhost:11434/v1/chat/completions",
                      "apiKey": "ollama",
                      "maxTokens": 8192,
                      "temperature": 0.1
                    }
                  },
                  "pipeline": {
                    "maxParallelism": 4,
                    "defaultTimeoutSeconds": 300
                  }
                }
                """;
                File.WriteAllText(factoryJsonPath, factoryJson);
            }

            // Initialize SQLite database (this happens via SqliteStateStore constructor)
            var dbPath = Path.Combine(dataPath, "factory.db");
            using var scope = services.CreateScope();
            var stateStore = scope.ServiceProvider.GetRequiredService<IStateStore>();
            // The SqliteStateStore constructor initializes the database
            _ = stateStore; // Force initialization

            return 0;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Init failed");
            return 1;
        }
    }
}



