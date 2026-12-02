using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace FinWell.Infrastructure.Integrations.Pluggy;

public sealed class PluggyOptions
{
    public const string DefaultWebhookHeader = "X-FinWell-Webhook-Secret";

    public string BaseUrl { get; set; } = "https://api.pluggy.ai";
    public string? ClientId { get; set; }
    public string? ClientSecret { get; set; }

    /// <summary>Shared secret sent by Pluggy in a custom header configured on the webhook.</summary>
    public string? WebhookSecret { get; set; }

    public string WebhookHeader { get; set; } = DefaultWebhookHeader;

    /// <summary>Days re-read on each sync to catch late changes (periodic reconciliation).</summary>
    public int ResyncDays { get; set; } = 7;

    public bool IsConfigured => !string.IsNullOrWhiteSpace(ClientId) && !string.IsNullOrWhiteSpace(ClientSecret);
}

/// <summary>Provider transaction normalized to what reconciliation needs. Amount is in BRL (signed).</summary>
public sealed record PluggyTransaction(string Id, DateOnly Date, string Description, decimal Amount, int? InstallmentNumber, int? TotalInstallments);

/// <summary>Port to the Pluggy API. Secrets stay in the backend; the frontend never calls Pluggy directly.</summary>
public interface IPluggyClient
{
    Task<IReadOnlyList<PluggyTransaction>> ListTransactionsAsync(string accountId, DateOnly from, CancellationToken ct);

    Task<string> CreateConnectTokenAsync(string? itemId, CancellationToken ct);

    Task DeleteItemAsync(string itemId, CancellationToken ct);
}

/// <summary>
/// HTTP adapter based on Pluggy's public API (auth → apiKey, connect_token, transactions, items).
/// Contract must be validated against the account's plan before production use (spec §11).
/// </summary>
public sealed class PluggyClient(HttpClient http, PluggyOptions options) : IPluggyClient
{
    private string? _apiKey;
    private DateTimeOffset _apiKeyExpires;

    public async Task<IReadOnlyList<PluggyTransaction>> ListTransactionsAsync(string accountId, DateOnly from, CancellationToken ct)
    {
        var result = new List<PluggyTransaction>();
        for (var page = 1; page <= 50; page++)
        {
            using var req = await RequestAsync(HttpMethod.Get,
                $"/transactions?accountId={Uri.EscapeDataString(accountId)}&from={from:yyyy-MM-dd}&pageSize=500&page={page}", ct);
            using var res = await http.SendAsync(req, ct);
            res.EnsureSuccessStatusCode();
            var body = await res.Content.ReadFromJsonAsync<TransactionsPage>(Json, ct) ?? new TransactionsPage();
            result.AddRange(body.Results.Select(t => new PluggyTransaction(
                t.Id, DateOnly.FromDateTime(t.Date.UtcDateTime), t.Description ?? "", t.Amount,
                t.CreditCardMetadata?.InstallmentNumber, t.CreditCardMetadata?.TotalInstallments)));
            if (page >= body.TotalPages) break;
        }
        return result;
    }

    public async Task<string> CreateConnectTokenAsync(string? itemId, CancellationToken ct)
    {
        using var req = await RequestAsync(HttpMethod.Post, "/connect_token", ct);
        req.Content = itemId is null ? JsonContent.Create(new { }) : JsonContent.Create(new { itemId });
        using var res = await http.SendAsync(req, ct);
        res.EnsureSuccessStatusCode();
        var body = await res.Content.ReadFromJsonAsync<JsonElement>(Json, ct);
        return body.GetProperty("accessToken").GetString() ?? throw new InvalidOperationException("Pluggy returned no connect token.");
    }

    public async Task DeleteItemAsync(string itemId, CancellationToken ct)
    {
        using var req = await RequestAsync(HttpMethod.Delete, $"/items/{Uri.EscapeDataString(itemId)}", ct);
        using var res = await http.SendAsync(req, ct);
        res.EnsureSuccessStatusCode();
    }

    private async Task<HttpRequestMessage> RequestAsync(HttpMethod method, string path, CancellationToken ct)
    {
        if (!options.IsConfigured) throw new InvalidOperationException("Pluggy is not configured.");
        if (_apiKey is null || DateTimeOffset.UtcNow >= _apiKeyExpires)
        {
            using var auth = await http.PostAsJsonAsync($"{options.BaseUrl}/auth", new { clientId = options.ClientId, clientSecret = options.ClientSecret }, ct);
            auth.EnsureSuccessStatusCode();
            _apiKey = (await auth.Content.ReadFromJsonAsync<JsonElement>(Json, ct)).GetProperty("apiKey").GetString();
            _apiKeyExpires = DateTimeOffset.UtcNow.AddMinutes(90);
        }
        var req = new HttpRequestMessage(method, options.BaseUrl + path);
        req.Headers.Add("X-API-KEY", _apiKey);
        return req;
    }

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private sealed class TransactionsPage
    {
        public int TotalPages { get; set; }
        public List<TransactionItem> Results { get; set; } = [];
    }

    private sealed class TransactionItem
    {
        public string Id { get; set; } = "";
        public DateTimeOffset Date { get; set; }
        public string? Description { get; set; }
        public decimal Amount { get; set; }
        [JsonPropertyName("creditCardMetadata")]
        public CardMetadata? CreditCardMetadata { get; set; }
    }

    private sealed class CardMetadata
    {
        public int? InstallmentNumber { get; set; }
        public int? TotalInstallments { get; set; }
    }
}
