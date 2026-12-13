namespace Factory.Git;

using Microsoft.Extensions.Logging;

/// <summary>
/// Read-only wrapper around IGitService that delegates read operations but prevents write operations.
/// Write operations (CommitAsync, PushBranchAsync, CreateBranchAsync) are no-ops that log and return default values.
/// </summary>
public sealed class ReadOnlyGitService : IGitService
{
    private readonly IGitService _inner;
    private readonly ILogger<ReadOnlyGitService>? _logger;

    public ReadOnlyGitService(IGitService inner, ILogger<ReadOnlyGitService>? logger = null)
    {
        _inner = inner;
        _logger = logger;
    }

    public Task<bool> IsRepositoryAsync(CancellationToken ct = default)
    {
        return _inner.IsRepositoryAsync(ct);
    }

    public Task<string> GetDiffAsync(string baseBranch = "main", CancellationToken ct = default)
    {
        return _inner.GetDiffAsync(baseBranch, ct);
    }

    public Task<string> CommitAsync(string message, CancellationToken ct = default)
    {
        _logger?.LogInformation("ReadOnly mode: skipping git commit (message: {Message})", message);
        return Task.FromResult(string.Empty);
    }

    public Task PushBranchAsync(string branchName, CancellationToken ct = default)
    {
        _logger?.LogInformation("ReadOnly mode: skipping git push (branch: {BranchName})", branchName);
        return Task.CompletedTask;
    }

    public Task<string> CreateBranchAsync(string branchName, CancellationToken ct = default)
    {
        _logger?.LogInformation("ReadOnly mode: skipping git branch creation (branch: {BranchName})", branchName);
        return Task.FromResult(branchName);
    }

    public Task<bool> HasUncommittedChangesAsync(CancellationToken ct = default)
    {
        return _inner.HasUncommittedChangesAsync(ct);
    }
}
