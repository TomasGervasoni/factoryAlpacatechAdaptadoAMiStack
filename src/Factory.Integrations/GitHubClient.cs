namespace Factory.Integrations;

using System.Net.Http.Json;
using System.Text.Json;

public interface IGitHubClient
{
    Task<PullRequest> CreatePullRequestAsync(CreatePullRequestRequest request, CancellationToken ct = default);
    Task<PullRequest?> GetPullRequestAsync(int number, CancellationToken ct = default);
    Task AddReviewCommentAsync(int prNumber, string body, string path, int line, CancellationToken ct = default);
}

public sealed class GitHubClient : IGitHubClient
{
    private readonly HttpClient _httpClient;
    private readonly string _owner;
    private readonly string _repo;
    private readonly string _token;

    public GitHubClient(HttpClient httpClient, string? owner = null, string? repo = null, string? token = null)
    {
        _httpClient = httpClient;
        _owner = owner ?? Environment.GetEnvironmentVariable("GITHUB_OWNER") ?? "";
        _repo = repo ?? Environment.GetEnvironmentVariable("GITHUB_REPO") ?? "";
        _token = token ?? Environment.GetEnvironmentVariable("GITHUB_TOKEN") ?? "";
        _httpClient.BaseAddress = new Uri("https://api.github.com");
        if (!string.IsNullOrWhiteSpace(_token))
        {
            _httpClient.DefaultRequestHeaders.Authorization =
                new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", _token);
        }

        _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd("SeniorityFactory/0.1");
    }

    public async Task<PullRequest> CreatePullRequestAsync(CreatePullRequestRequest request, CancellationToken ct = default)
    {
        RequireConfiguration();
        var body = new
        {
            title = request.Title,
            body = request.Body,
            head = request.Head,
            @base = request.Base,
            draft = request.Draft
        };

        using var response = await _httpClient.PostAsJsonAsync($"/repos/{_owner}/{_repo}/pulls", body, ct);
        await EnsureSuccessAsync(response, ct);
        using var result = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);

        return new PullRequest(
            Number: result.RootElement.GetProperty("number").GetInt32(),
            Url: result.RootElement.GetProperty("html_url").GetString()!,
            Title: result.RootElement.GetProperty("title").GetString()!,
            State: result.RootElement.GetProperty("state").GetString()!);
    }

    public async Task<PullRequest?> GetPullRequestAsync(int number, CancellationToken ct = default)
    {
        RequireConfiguration();
        using var response = await _httpClient.GetAsync($"/repos/{_owner}/{_repo}/pulls/{number}", ct);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return null;
        }

        await EnsureSuccessAsync(response, ct);
        using var result = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);

        return new PullRequest(
            Number: result.RootElement.GetProperty("number").GetInt32(),
            Url: result.RootElement.GetProperty("html_url").GetString()!,
            Title: result.RootElement.GetProperty("title").GetString()!,
            State: result.RootElement.GetProperty("state").GetString()!);
    }

    public async Task AddReviewCommentAsync(int prNumber, string body, string path, int line, CancellationToken ct = default)
    {
        RequireConfiguration();
        var payload = new { body, path, line, side = "RIGHT" };
        using var response = await _httpClient.PostAsJsonAsync(
            $"/repos/{_owner}/{_repo}/pulls/{prNumber}/comments", payload, ct);
        await EnsureSuccessAsync(response, ct);
    }

    private void RequireConfiguration()
    {
        if (string.IsNullOrWhiteSpace(_token) || string.IsNullOrWhiteSpace(_owner) || string.IsNullOrWhiteSpace(_repo))
        {
            throw new InvalidOperationException(
                "GitHub is not configured. Set GITHUB_TOKEN, GITHUB_OWNER and GITHUB_REPO, or use --offline.");
        }
    }

    private static async Task EnsureSuccessAsync(HttpResponseMessage response, CancellationToken ct)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }

        var error = await response.Content.ReadAsStringAsync(ct);
        throw new HttpRequestException($"GitHub API returned {(int)response.StatusCode}: {error}");
    }
}

public sealed record CreatePullRequestRequest(string Title, string Body, string Head, string Base, bool Draft);
public sealed record PullRequest(int Number, string Url, string Title, string State);
