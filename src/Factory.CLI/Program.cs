using Factory.Agents;
using Factory.CLI.Commands;
using Factory.Core;
using Factory.Core.Abstractions;
using Factory.Core.Services;
using Factory.Git;
using Factory.Integrations;
using Factory.Integrations.Stitch;
using Factory.Learn;
using Factory.Orchestration;
using Factory.Orchestration.PhaseRunners;
using Factory.Review;
using Factory.Review.Audit;
using Factory.Ship;
using Factory.Verify;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Spectre.Console.Cli;
using System.Diagnostics;
using System.Runtime.InteropServices;

// Parse --repo before Spectre.Console.Cli sees it
var argsArray = args;
RepoContext repo;
try
{
    repo = RepoContext.FromArgs(ref argsArray);
}
catch (ArgumentException ex)
{
    Console.Error.WriteLine(ex.Message);
    return 1;
}

var builder = Host.CreateApplicationBuilder(argsArray);

var dataPath = builder.Configuration["Factory:DataPath"] ?? Path.Combine(AppContext.BaseDirectory, "data");
Directory.CreateDirectory(Path.Combine(dataPath, "runs"));

var promptsPath = builder.Configuration["Factory:PromptsPath"] ?? PromptLibrary.FindRoot(AppContext.BaseDirectory);
builder.Services.AddSingleton(new PromptLibrary(promptsPath));

builder.Services.AddSingleton(repo);
builder.Services.AddSingleton<IStateStore>(_ => new SqliteStateStore(Path.Combine(dataPath, "factory.db")));

if (repo.ReadOnly)
{
    // Read-only mode: artifacts go to data/runs (inside seniority-factory), not the project's docs/factory
    builder.Services.AddSingleton<IArtifactStore>(_ => new FileArtifactStore(Path.Combine(dataPath, "runs")));
    builder.Services.AddSingleton<IGitService>(sp => new ReadOnlyGitService(new GitService(repo.RepoPath), sp.GetService<ILogger<ReadOnlyGitService>>()));
}
else
{
    // Normal mode: artifacts go to project's docs/factory
    builder.Services.AddSingleton<IArtifactStore>(_ => new FileArtifactStore(Path.Combine(repo.RepoPath, "docs", "factory")));
    builder.Services.AddSingleton<IGitService>(_ => new GitService(repo.RepoPath));
}

builder.Services.AddSingleton<IPolicyEngine, NullPolicyEngine>();
builder.Services.AddSingleton<IModelRouter>(sp => new ModelRouter(builder.Configuration));
builder.Services.AddHttpClient<IGitHubClient, GitHubClient>();
builder.Services.AddHttpClient<ILinearClient, LinearClient>();

// Stitch client
var stitchApiKey = builder.Configuration["STITCH_API_KEY"] ?? builder.Configuration["Factory:StitchApiKey"];
builder.Services.AddSingleton<IStitchClient>(_ => new StitchCliClient(
    stitchApiKey,
    (psi, ct) =>
    {
        using var process = Process.Start(psi);
        if (process == null) return Task.FromResult((Exit: -1, Out: "", Err: "Failed to start process"));
        
        var outTask = process.StandardOutput.ReadToEndAsync();
        var errTask = process.StandardError.ReadToEndAsync();
        var waitTask = process.WaitForExitAsync(ct);
        
        Task.WaitAll(outTask, errTask, waitTask);
        return Task.FromResult((Exit: process.ExitCode, Out: outTask.Result, Err: errTask.Result));
    }));

// Phase runners
builder.Services.AddTransient<SpecPhaseRunner>();
builder.Services.AddTransient<PlanPhaseRunner>();
builder.Services.AddTransient<BuildPhaseRunner>();
builder.Services.AddTransient<VerifyPhaseRunner>();
builder.Services.AddTransient<ShipPhaseRunner>();
builder.Services.AddTransient<LearnPhaseRunner>();
builder.Services.AddTransient<AdversarialReviewEngine>();

// Pipeline engine
builder.Services.AddSingleton<PipelineEngine>();

// Commands
builder.Services.AddTransient<InitCommand>();
builder.Services.AddTransient<SpecCommand>();
builder.Services.AddTransient<PlanCommand>();
builder.Services.AddTransient<BuildCommand>();
builder.Services.AddTransient<ReviewCommand>();
builder.Services.AddTransient<VerifyCommand>();
builder.Services.AddTransient<ShipCommand>();
builder.Services.AddTransient<LearnCommand>();
builder.Services.AddTransient<RunCommand>();
builder.Services.AddTransient<StatusCommand>();
builder.Services.AddTransient<ResumeCommand>();
builder.Services.AddTransient<DemoCommand>();
builder.Services.AddTransient<DesignCommand>();

var app = builder.Build();

// Store service provider for command access
ServiceProviderHolder.Provider = app.Services;

var commandApp = new CommandApp();
commandApp.Configure(config =>
{
    config.SetApplicationName("factory");
    config.CaseSensitivity(CaseSensitivity.None);

    config.AddCommand<InitCommand>("init")
        .WithDescription("Initialize the factory (create data/, docs/factory/, factory.json, SQLite DB)");

    config.AddCommand<SpecCommand>("spec")
        .WithDescription("Create feature specification (spec.md, criteria.json, context.json)");

    config.AddCommand<PlanCommand>("plan")
        .WithDescription("Create implementation plan (plan.md, tasks.json, traceability.json)");

    config.AddCommand<BuildCommand>("build")
        .WithDescription("Execute build tasks from plan");

    config.AddCommand<ReviewCommand>("review")
        .WithDescription("Run adversarial code review");

    config.AddCommand<VerifyCommand>("verify")
        .WithDescription("Run acceptance criteria verification");

    config.AddCommand<ShipCommand>("ship")
        .WithDescription("Generate PR and QA notes");

    config.AddCommand<LearnCommand>("learn")
        .WithDescription("Extract patterns and generate regression tests");

    config.AddCommand<RunCommand>("run")
        .WithDescription("Run the full pipeline or a subset of phases");

    config.AddCommand<StatusCommand>("status")
        .WithDescription("Show status of features and runs");

    config.AddCommand<ResumeCommand>("resume")
        .WithDescription("Resume a failed run from its current phase");

    config.AddCommand<DemoCommand>("demo")
        .WithDescription("Run end-to-end demo pipeline in offline mode");

    config.AddCommand<DesignCommand>("design")
        .WithDescription("Run design phase (Stitch + audit) for a feature");
});

return commandApp.Run(argsArray);

public sealed class NullPolicyEngine : IPolicyEngine
{
    public Task<PolicyDecision> EvaluateAsync(string policy, object input, CancellationToken ct = default) => Task.FromResult(new PolicyDecision(true, [], new()));
    public Task<PolicyDecision> EvaluateAsync(string policy, string inputJson, CancellationToken ct = default) => Task.FromResult(new PolicyDecision(true, [], new()));
    public Task<bool> IsAllowedAsync(string agent, string action, object resource, CancellationToken ct = default) => Task.FromResult(true);
}

// Simple service provider holder for command access
public static class ServiceProviderHolder
{
    public static IServiceProvider? Provider { get; set; }
}