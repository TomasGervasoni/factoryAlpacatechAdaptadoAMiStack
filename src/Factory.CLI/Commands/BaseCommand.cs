namespace Factory.CLI.Commands;

using System.ComponentModel;
using Spectre.Console.Cli;

/// <summary>
/// Base class for all factory commands with common settings.
/// </summary>
public abstract class BaseCommand<TSettings> : Command<TSettings>
    where TSettings : BaseSettings
{
    protected readonly IServiceProvider _services;

    protected BaseCommand()
    {
        _services = ServiceProviderHolder.Provider ?? throw new InvalidOperationException("Service provider not initialized");
    }
}

/// <summary>
/// Common settings for all commands.
/// </summary>
public abstract class BaseSettings : CommandSettings
{
    [CommandOption("--offline")]
    [Description("Run in offline mode without API calls")]
    public bool Offline { get; set; }

    [CommandOption("--data-path")]
    [Description("Path to data directory")]
    public string? DataPath { get; set; }
}