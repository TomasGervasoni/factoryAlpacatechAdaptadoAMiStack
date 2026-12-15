namespace Factory.Verify.Tests;

using Xunit;

public sealed class CodeRabbitGateTests
{
    private const string Major = "{\"type\":\"finding\",\"severity\":\"major\",\"title\":\"Bug\",\"fileName\":\"a.cs\"}\n{\"type\":\"complete\",\"status\":\"review_completed\"}";
    private const string Minor = "{\"type\":\"finding\",\"severity\":\"minor\",\"title\":\"Nit\",\"fileName\":\"a.cs\"}\n{\"type\":\"complete\"}";
    private const string Clean = "{\"type\":\"complete\",\"findings\":0}";

    private static CodeRabbitGate Gate(Queue<(int, string)> outputs, List<int> fixes, int rounds = 5, Func<TimeSpan, CancellationToken, Task>? delay = null) =>
        new(_ => Task.FromResult(outputs.Dequeue()),
            (f, _) => { fixes.Add(f.Count); return Task.CompletedTask; },
            rounds, TimeSpan.FromMinutes(1), 3, delay ?? ((_, _) => Task.CompletedTask));

    [Fact]
    public async Task CleanFirstRound_Passes_AndMinorIsIgnored()
    {
        var fixes = new List<int>();
        var r = await Gate(new Queue<(int, string)>([(0, Minor)]), fixes).RunAsync(default);
        Assert.True(r.Passed);
        Assert.Empty(fixes);
    }

    [Fact]
    public async Task MajorThenFixed_PassesAfterSecondRound()
    {
        var fixes = new List<int>();
        var r = await Gate(new Queue<(int, string)>([(0, Major), (0, Clean)]), fixes).RunAsync(default);
        Assert.True(r.Passed);
        Assert.Equal(2, r.Rounds);
        Assert.Equal([1], fixes);
    }

    [Fact]
    public async Task NeverConverges_StopsAtMaxRoundsAndReportsRemaining()
    {
        var fixes = new List<int>();
        var q = new Queue<(int, string)>(Enumerable.Repeat((0, Major), 3));
        var r = await Gate(q, fixes, rounds: 3).RunAsync(default);
        Assert.False(r.Passed);
        Assert.False(r.AuditFell);
        Assert.Single(r.Remaining);
        Assert.Contains("no convergió", r.Message);
        Assert.Equal(2, fixes.Count);
    }

    [Fact]
    public async Task NotInstalled_IsAuditFell_WithClearMessage()
    {
        var gate = new CodeRabbitGate(_ => throw new FileNotFoundException("coderabbit"), (_, _) => Task.CompletedTask);
        var r = await gate.RunAsync(default);
        Assert.False(r.Passed);
        Assert.True(r.AuditFell);
        Assert.Contains("no está instalado", r.Message);
    }

    [Fact]
    public async Task SignedOut_IsAuditFell()
    {
        var r = await Gate(new Queue<(int, string)>([(1, "Status : signed out")]), []).RunAsync(default);
        Assert.True(r.AuditFell);
        Assert.Contains("auth login", r.Message);
    }

    [Fact]
    public async Task RateLimit_WaitsAndRetries_InsteadOfFailing()
    {
        var waited = 0;
        var q = new Queue<(int, string)>([(1, "429 rate limit reached"), (0, Clean)]);
        var r = await Gate(q, [], delay: (_, _) => { waited++; return Task.CompletedTask; }).RunAsync(default);
        Assert.True(r.Passed);
        Assert.Equal(1, waited);
    }
}
