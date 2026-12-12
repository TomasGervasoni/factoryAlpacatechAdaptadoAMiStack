using Factory.Core.Abstractions;
using Factory.Core.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Spectre.Console.Cli;

var builder = Host.CreateApplicationBuilder(args);
var dataPath = builder.Configuration["Factory:DataPath"] ?? Path.Combine(AppContext.BaseDirectory, "data");
Directory.CreateDirectory(Path.Combine(dataPath, "runs"));
builder.Services.AddSingleton<IStateStore>(_ => new SqliteStateStore(Path.Combine(dataPath, "factory.db")));
builder.Services.AddSingleton<IArtifactStore>(_ => new FileArtifactStore(Path.Combine(dataPath, "runs")));
builder.Services.AddSingleton<IPolicyEngine, NullPolicyEngine>();

var app = builder.Build();
var commandApp = new CommandApp();
commandApp.Configure(config => config.SetApplicationName("factory"));
return commandApp.Run(args);

public sealed class NullPolicyEngine : IPolicyEngine
{
    public Task<PolicyDecision> EvaluateAsync(string policy, object input, CancellationToken ct = default) => Task.FromResult(new PolicyDecision(true, [], new()));
    public Task<PolicyDecision> EvaluateAsync(string policy, string inputJson, CancellationToken ct = default) => Task.FromResult(new PolicyDecision(true, [], new()));
    public Task<bool> IsAllowedAsync(string agent, string action, object resource, CancellationToken ct = default) => Task.FromResult(true);
}
