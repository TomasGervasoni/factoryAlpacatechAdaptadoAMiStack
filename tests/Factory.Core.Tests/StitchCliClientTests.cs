namespace Factory.Core.Tests;

using Factory.Integrations.Stitch;
using System.Diagnostics;
using Xunit;

public sealed class StitchCliClientTests
{
    [Fact]
    public void NotConfigured_WhenNoKey()
    {
        var client = new StitchCliClient(apiKey: null, run: (_, _) => throw new InvalidOperationException("Should not be called"));

        Assert.False(client.IsConfigured);
    }

    [Fact]
    public void IsConfigured_WhenKeyProvided()
    {
        var client = new StitchCliClient(apiKey: "test-key", run: (_, _) => throw new InvalidOperationException("Should not be called"));

        Assert.True(client.IsConfigured);
    }

    [Fact]
    public void IsConfigured_False_WhenEmptyKey()
    {
        var client = new StitchCliClient(apiKey: "", run: (_, _) => throw new InvalidOperationException("Should not be called"));

        Assert.False(client.IsConfigured);
    }

    [Fact]
    public void IsConfigured_False_WhenWhitespaceKey()
    {
        var client = new StitchCliClient(apiKey: "   ", run: (_, _) => throw new InvalidOperationException("Should not be called"));

        Assert.False(client.IsConfigured);
    }

    private const string ProjectJson = "{\"success\":true,\"data\":{\"id\":\"123\"}}";
    private const string MessageJson = "{\"success\":true,\"data\":{\"screens\":[{\"title\":\"Login\",\"htmlCode\":{\"downloadUrl\":\"https://x/dl\"}}]}}";

    private static StitchProcessRunner Runner(List<string[]> calls, int exit = 0) => (psi, _) =>
    {
        calls.Add(psi.ArgumentList.ToArray());
        var isProject = psi.ArgumentList.Contains("project");
        return Task.FromResult((Exit: exit, Out: isProject ? ProjectJson : MessageJson, Err: ""));
    };

    [Fact]
    public async Task GenerateAsync_NonJsonFailure_ReturnsOkFalseWithError()
    {
        var client = new StitchCliClient("test-key", (_, _) => Task.FromResult((Exit: 1, Out: "", Err: "Stitch error: something went wrong")));

        var result = await client.GenerateAsync("test prompt", Path.GetTempPath(), CancellationToken.None);

        Assert.False(result.Ok);
        Assert.Contains("something went wrong", result.Error);
        Assert.Empty(result.Screens);
    }

    [Fact]
    public async Task GenerateAsync_KeyGoesInEnvironment_NotInArgs()
    {
        var envs = new List<string?>();
        var args = new List<string>();
        var client = new StitchCliClient("secret-api-key", (psi, _) =>
        {
            envs.Add(psi.Environment["STITCH_API_KEY"]);
            args.AddRange(psi.ArgumentList);
            return Task.FromResult((Exit: 0, Out: "{\"success\":false}", Err: ""));
        });

        await client.GenerateAsync("test prompt", Path.GetTempPath(), CancellationToken.None);

        Assert.All(envs, e => Assert.Equal("secret-api-key", e));
        Assert.DoesNotContain("secret-api-key", string.Join(" ", args));
    }

    [Fact]
    public async Task GenerateAsync_UsesCanvasFlow_AndSavesScreenHtml()
    {
        var calls = new List<string[]>();
        var dir = Path.Combine(Path.GetTempPath(), "stitch-" + Guid.NewGuid());
        var client = new StitchCliClient("k", Runner(calls), (_, _, _) => Task.FromResult("{\"dataString\":\"<html>ok</html>\"}"));

        var result = await client.GenerateAsync("login screen", dir, CancellationToken.None);

        Assert.True(result.Ok);
        Assert.Equal(["01-Login.html"], result.Screens);
        Assert.Equal("<html>ok</html>", await File.ReadAllTextAsync(Path.Combine(dir, "01-Login.html")));
        Assert.Equal(["create", "project"], calls[0].Skip(2).Take(2));
        Assert.Equal(["create", "message", "login screen"], calls[1].Skip(2).Take(3));
        Assert.Contains("--wait", calls[1]);
        Assert.Contains("123", calls[1]);
    }

    [Fact]
    public async Task GenerateAsync_TrustsJsonSuccess_EvenIfNodeExitsNonZero()
    {
        var dir = Path.Combine(Path.GetTempPath(), "stitch-" + Guid.NewGuid());
        var client = new StitchCliClient("k", Runner([], exit: -1073740791), (_, _, _) => Task.FromResult("<html/>"));

        var result = await client.GenerateAsync("p", dir, CancellationToken.None);

        Assert.True(result.Ok);
    }

    [Fact]
    public async Task GenerateAsync_RespectsCancellation()
    {
        var cts = new CancellationTokenSource();
        var started = new TaskCompletionSource<bool>();

        var client = new StitchCliClient("test-key", async (psi, ct) =>
        {
            started.SetResult(true);
            await Task.Delay(Timeout.Infinite, ct);
            return (Exit: -1, Out: "", Err: "cancelled");
        });

        var task = client.GenerateAsync("test prompt", Path.GetTempPath(), cts.Token);
        await started.Task;
        cts.Cancel();

        await Assert.ThrowsAsync<TaskCanceledException>(() => task);
    }
}
