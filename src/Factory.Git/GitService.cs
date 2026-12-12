namespace Factory.Git;

using System.Diagnostics;
using System.Text;

/// <summary>
/// Thin wrapper around the git executable. Keeping this dependency as a subprocess
/// avoids native binaries and makes the behavior identical on Windows, Linux and CI.
/// </summary>
public interface IGitService
{
    Task<bool> IsRepositoryAsync(CancellationToken ct = default);
    Task<string> GetDiffAsync(string baseBranch = "main", CancellationToken ct = default);
    Task<string> CommitAsync(string message, CancellationToken ct = default);
    Task PushBranchAsync(string branchName, CancellationToken ct = default);
    Task<string> CreateBranchAsync(string branchName, CancellationToken ct = default);
    Task<bool> HasUncommittedChangesAsync(CancellationToken ct = default);
}

public sealed class GitService : IGitService
{
    private readonly string _repoPath;

    public GitService(string? repoPath = null)
    {
        _repoPath = Path.GetFullPath(repoPath ?? Directory.GetCurrentDirectory());
    }

    public async Task<bool> IsRepositoryAsync(CancellationToken ct = default)
    {
        var result = await RunAsync(["rev-parse", "--is-inside-work-tree"], ct);
        return result.ExitCode == 0 && result.StdOut.Trim().Equals("true", StringComparison.OrdinalIgnoreCase);
    }

    public async Task<string> GetDiffAsync(string baseBranch = "main", CancellationToken ct = default)
    {
        var baseExists = await RunAsync(["rev-parse", "--verify", baseBranch], ct);
        var range = baseExists.ExitCode == 0 ? $"{baseBranch}...HEAD" : "HEAD";
        var result = await RunAsync(["diff", "--no-color", range], ct);
        if (result.ExitCode != 0)
        {
            throw new InvalidOperationException($"git diff failed: {result.StdErr.Trim()}");
        }

        return result.StdOut;
    }

    public async Task<string> CommitAsync(string message, CancellationToken ct = default)
    {
        var add = await RunAsync(["add", "-A"], ct);
        if (add.ExitCode != 0)
        {
            throw new InvalidOperationException($"git add failed: {add.StdErr.Trim()}");
        }

        var commit = await RunAsync(["commit", "-m", message], ct);
        if (commit.ExitCode != 0)
        {
            throw new InvalidOperationException($"git commit failed: {commit.StdErr.Trim()}");
        }

        var head = await RunAsync(["rev-parse", "HEAD"], ct);
        return head.StdOut.Trim();
    }

    public async Task PushBranchAsync(string branchName, CancellationToken ct = default)
    {
        var result = await RunAsync(["push", "-u", "origin", branchName], ct);
        if (result.ExitCode != 0)
        {
            throw new InvalidOperationException($"git push failed: {result.StdErr.Trim()}");
        }
    }

    public async Task<string> CreateBranchAsync(string branchName, CancellationToken ct = default)
    {
        var result = await RunAsync(["checkout", "-b", branchName], ct);
        if (result.ExitCode != 0)
        {
            throw new InvalidOperationException($"git checkout failed: {result.StdErr.Trim()}");
        }

        return branchName;
    }

    public async Task<bool> HasUncommittedChangesAsync(CancellationToken ct = default)
    {
        var result = await RunAsync(["status", "--porcelain"], ct);
        return result.ExitCode == 0 && !string.IsNullOrWhiteSpace(result.StdOut);
    }

    private async Task<ProcessResult> RunAsync(string[] arguments, CancellationToken ct)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = "git",
            WorkingDirectory = _repoPath,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = new Process { StartInfo = startInfo };
        process.Start();

        var stdOutTask = process.StandardOutput.ReadToEndAsync(ct);
        var stdErrTask = process.StandardError.ReadToEndAsync(ct);
        await process.WaitForExitAsync(ct);

        return new ProcessResult(process.ExitCode, await stdOutTask, await stdErrTask);
    }

    private sealed record ProcessResult(int ExitCode, string StdOut, string StdErr);
}
