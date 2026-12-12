namespace Factory.Core.Tests;

using Factory.CLI.Commands;
using Factory.Core.Abstractions;
using Factory.Core.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Spectre.Console.Cli;
using System.Linq;
using Xunit;

public class InitCommandTests
{
    private readonly IServiceProvider _services;
    private readonly string _testDataPath;

    public InitCommandTests()
    {
        _testDataPath = Path.Combine(Path.GetTempPath(), "factory_test_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(_testDataPath);
        Directory.CreateDirectory(Path.Combine(_testDataPath, "runs"));
        var services = new ServiceCollection();
        services.AddSingleton<IStateStore>(_ => new SqliteStateStore(Path.Combine(_testDataPath, "factory.db")));
        services.AddSingleton<IArtifactStore>(_ => new FileArtifactStore(Path.Combine(_testDataPath, "runs")));
        services.AddSingleton<IPolicyEngine, TestNullPolicyEngine>();
        services.AddLogging();
        _services = services.BuildServiceProvider();

        // Initialize ServiceProviderHolder for BaseCommand
        ServiceProviderHolder.Provider = _services;
    }

    private static CommandContext CreateTestContext()
    {
        // Create a minimal IRemainingArguments implementation for testing
        var remainingArgs = new TestRemainingArguments();
        return new CommandContext(Array.Empty<string>(), remainingArgs, "init", null);
    }

    private sealed class TestRemainingArguments : IRemainingArguments
    {
        public ILookup<string, string?> Parsed => Enumerable.Empty<KeyValuePair<string, string?>>().ToLookup(kvp => kvp.Key, kvp => kvp.Value);
        public IReadOnlyList<string> Raw => Array.Empty<string>();
    }

    private int RunInitCommand(string dataPath, bool force)
    {
        var command = new InitCommand();
        var settings = new InitSettings { DataPath = dataPath, Force = force };
        return command.ExecuteInternal(settings, _services);
    }

    [Fact]
    public void Init_CreatesDataDirectory()
    {
        // Arrange
        var dataPath = Path.Combine(_testDataPath, "data");

        // Act - Execute the real command logic
        var result = RunInitCommand(dataPath, true);

        // Assert
        Assert.Equal(0, result);
        Assert.True(Directory.Exists(dataPath));
        Assert.True(Directory.Exists(Path.Combine(dataPath, "runs")));
    }

    [Fact]
    public void Init_CreatesDocsFactoryDirectory()
    {
        // Arrange
        var dataPath = Path.Combine(_testDataPath, "data");

        // Act - Execute the real command logic
        var result = RunInitCommand(dataPath, true);

        // Assert
        Assert.Equal(0, result);
        var basePath = Path.GetDirectoryName(dataPath) ?? _testDataPath;
        var docsFactoryPath = Path.Combine(basePath, "docs", "factory");
        Assert.True(Directory.Exists(docsFactoryPath));
    }

    [Fact]
    public void Init_CreatesFactoryJson()
    {
        // Arrange
        var dataPath = Path.Combine(_testDataPath, "data");
        var basePath = Path.GetDirectoryName(dataPath) ?? _testDataPath;
        var factoryJsonPath = Path.Combine(basePath, "factory.json");

        // Act
        var result = RunInitCommand(dataPath, true);

        // Assert
        Assert.Equal(0, result);
        Assert.True(File.Exists(factoryJsonPath));

        var content = File.ReadAllText(factoryJsonPath);
        Assert.Contains("version", content);
        Assert.Contains("models", content);
        Assert.Contains("nemotron", content);
    }

    [Fact]
    public void Init_Idempotent_DoesNotFailOnSecondRun()
    {
        // Arrange
        var dataPath = Path.Combine(_testDataPath, "data");

        // Act - First run
        var result1 = RunInitCommand(dataPath, true);
        // Act - Second run
        var result2 = RunInitCommand(dataPath, true);

        // Assert
        Assert.Equal(0, result1);
        Assert.Equal(0, result2);
        Assert.True(Directory.Exists(dataPath));
        var basePath = Path.GetDirectoryName(dataPath) ?? _testDataPath;
        Assert.True(File.Exists(Path.Combine(basePath, "factory.json")));
    }

    [Fact]
    public void Init_CreatesSqliteDatabase()
    {
        // Arrange
        var dataPath = Path.Combine(_testDataPath, "data");
        // The IStateStore singleton is registered with _testDataPath/factory.db
        var dbPath = Path.Combine(_testDataPath, "factory.db");

        // Act
        var result = RunInitCommand(dataPath, true);

        // Assert
        Assert.Equal(0, result);
        Assert.True(File.Exists(dbPath));

        // Verify database has required tables (InitializeDatabase creates 'runs'; 'phase_results' is created lazily)
        using var connection = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={dbPath}");
        connection.Open();
        var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT name FROM sqlite_master WHERE type='table'";
        var tables = new List<string>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            tables.Add(reader.GetString(0));
        }
        Assert.Contains("runs", tables);
    }

    [Fact]
    public void Init_WithoutForce_DoesNotOverwriteExistingFactoryJson()
    {
        // Arrange
        var dataPath = Path.Combine(_testDataPath, "data");
        var basePath = Path.GetDirectoryName(dataPath) ?? _testDataPath;
        var factoryJsonPath = Path.Combine(basePath, "factory.json");

        // Create a custom factory.json first
        Directory.CreateDirectory(_testDataPath);
        File.WriteAllText(factoryJsonPath, "{ \"custom\": true }");

        // Act
        var result = RunInitCommand(dataPath, false);

        // Assert
        Assert.Equal(0, result);
        var content = File.ReadAllText(factoryJsonPath);
        Assert.Contains("custom", content); // Original content preserved
    }
}