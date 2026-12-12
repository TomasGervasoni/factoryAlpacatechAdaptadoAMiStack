namespace Factory.Integrations;

using System.Net.Http.Json;
using System.Text.Json;

public interface ILinearClient
{
    Task UpdateTicketAsync(string ticketId, LinearTicketUpdate update, CancellationToken ct = default);
    Task<string> CreateIssueAsync(LinearCreateIssueRequest request, CancellationToken ct = default);
}

public sealed class LinearClient : ILinearClient
{
    private readonly HttpClient _httpClient;
    private readonly string _apiKey;

    public LinearClient(HttpClient httpClient, string? apiKey = null)
    {
        _httpClient = httpClient;
        _apiKey = apiKey ?? Environment.GetEnvironmentVariable("LINEAR_API_KEY") ?? "";
        _httpClient.BaseAddress = new Uri("https://api.linear.app/graphql");
        if (!string.IsNullOrWhiteSpace(_apiKey))
        {
            _httpClient.DefaultRequestHeaders.Authorization =
                new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", _apiKey);
        }
    }

    public async Task UpdateTicketAsync(string ticketId, LinearTicketUpdate update, CancellationToken ct = default)
    {
        RequireApiKey();
        const string mutation = """
            mutation UpdateIssue($id: String!, $input: IssueUpdateInput!) {
              issueUpdate(id: $id, input: $input) {
                success
                issue { id identifier url }
              }
            }
            """;

        var request = new
        {
            query = mutation,
            variables = new
            {
                id = ticketId,
                input = new { state = update.Status, comment = update.Comment }
            }
        };

        using var response = await _httpClient.PostAsJsonAsync("", request, ct);
        await EnsureSuccessAsync(response, ct);
    }

    public async Task<string> CreateIssueAsync(LinearCreateIssueRequest request, CancellationToken ct = default)
    {
        RequireApiKey();
        const string mutation = """
            mutation CreateIssue($input: IssueCreateInput!) {
              issueCreate(input: $input) {
                success
                issue { id identifier url }
              }
            }
            """;

        var payload = new
        {
            query = mutation,
            variables = new { input = request }
        };

        using var response = await _httpClient.PostAsJsonAsync("", payload, ct);
        await EnsureSuccessAsync(response, ct);
        using var result = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
        return result.RootElement.GetProperty("data").GetProperty("issueCreate").GetProperty("issue").GetProperty("url").GetString()!;
    }

    private void RequireApiKey()
    {
        if (string.IsNullOrWhiteSpace(_apiKey))
        {
            throw new InvalidOperationException("Linear is not configured. Set LINEAR_API_KEY or use --offline.");
        }
    }

    private static async Task EnsureSuccessAsync(HttpResponseMessage response, CancellationToken ct)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }

        var error = await response.Content.ReadAsStringAsync(ct);
        throw new HttpRequestException($"Linear API returned {(int)response.StatusCode}: {error}");
    }
}

public sealed record LinearTicketUpdate(string Status, string? Comment, string? PrUrl);
public sealed record LinearCreateIssueRequest(string TeamId, string Title, string Description, string[]? LabelIds);
