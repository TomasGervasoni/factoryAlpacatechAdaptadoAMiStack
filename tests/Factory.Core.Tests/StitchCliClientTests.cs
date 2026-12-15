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

    [Fact]
    public async Task GenerateAsync_NonZeroExit_ReturnsOkFalseWithError()
    {
        var client = new StitchCliClient(
            apiKey: "test-key",
            run: (_, _) => Task.FromResult((Exit: 1, Out: "", Err: "Stitch error: something went wrong")));

        var result = await client.GenerateAsync("test prompt", "/tmp/out", CancellationToken.None);

        Assert.False(result.Ok);
        Assert.Contains("something went wrong", result.Error);
        Assert.Empty(result.Screens);
        Assert.Empty(result.Images);
    }

    [Fact]
    public async Task GenerateAsync_KeyGoesInEnvironment_NotInArgs()
    {
        ProcessStartInfo? capturedStartInfo = null;

        var client = new StitchCliClient(
            apiKey: "secret-api-key",
            run: (psi, _) =>
            {
                capturedStartInfo = psi;
                return Task.FromResult((Exit: 0, Out: "", Err: ""));
            });

        await client.GenerateAsync("test prompt", "/tmp/out", CancellationToken.None);

        Assert.NotNull(capturedStartInfo);
        Assert.Equal("secret-api-key", capturedStartInfo!.Environment["STITCH_API_KEY"]);
        Assert.DoesNotContain("secret-api-key", string.Join(" ", capturedStartInfo.ArgumentList ?? []));
    }

    [Fact]
    public async Task GenerateAsync_UsesPublishedGenerateScreenSyntax()
    {
        ProcessStartInfo? psi0 = null;
        var client = new StitchCliClient("k", (psi, _) => { psi0 = psi; return Task.FromResult((Exit: 0, Out: "", Err: "")); });

        await client.GenerateAsync("login screen", Path.GetTempPath(), CancellationToken.None);

        var args = psi0!.ArgumentList.ToArray();
        Assert.Equal(["generate", "screen"], args.Skip(2).Take(2));
        Assert.Contains("--new-project", args);
        Assert.Contains("login screen", args);
        Assert.DoesNotContain("--out-dir", args);
    }

    [Fact]
    public async Task GenerateAsync_Success_ReturnsScreensAndImages()
    {
        var client = new StitchCliClient(
            apiKey: "test-key",
            run: (_, _) => Task.FromResult((Exit: 0, Out: "screen1.html\nscreen2.html\nimage1.png", Err: "")));

        var result = await client.GenerateAsync("test prompt", "/tmp/out", CancellationToken.None);

        Assert.True(result.Ok);
        Assert.Equal(["screen1.html", "screen2.html"], result.Screens);
        Assert.Equal(["image1.png"], result.Images);
        Assert.Null(result.Error);
    }

    [Fact]
    public async Task GenerateAsync_RespectsCancellation()
    {
        var cts = new CancellationTokenSource();
        var started = new TaskCompletionSource<bool>();

        var client = new StitchCliClient(
            apiKey: "test-key",
            run: async (psi, ct) =>
            {
                started.SetResult(true);
                await Task.Delay(Timeout.Infinite, ct);
                return (Exit: -1, Out: "", Err: "cancelled");
            });

        var task = client.GenerateAsync("test prompt", "/tmp/out", cts.Token);
        await started.Task; // wait for run to be called
        cts.Cancel();

        await Assert.ThrowsAsync<TaskCanceledException>(() => task);
    }
}
