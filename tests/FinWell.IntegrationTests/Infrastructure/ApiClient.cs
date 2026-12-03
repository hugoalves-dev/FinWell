using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace FinWell.IntegrationTests.Infrastructure;

/// <summary>Thin HTTP helper acting as one user of the SPA.</summary>
public sealed class ApiClient
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    public ApiClient(HttpClient http, string email)
    {
        Http = http;
        Email = email;
        Http.DefaultRequestHeaders.Add("X-Dev-User", email);
        Http.DefaultRequestHeaders.Add("X-FinWell-Client", "web");
    }

    public HttpClient Http { get; }
    public string Email { get; }

    public async Task<JsonElement> GetAsync(string url)
    {
        var res = await Http.GetAsync(url);
        return await Read(res, HttpStatusCode.OK);
    }

    public Task<HttpResponseMessage> RawPostAsync(string url, object? body, string? idempotencyKey = null)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(body, options: Json) };
        req.Headers.Add("Idempotency-Key", idempotencyKey ?? Guid.NewGuid().ToString());
        return Http.SendAsync(req);
    }

    public async Task<JsonElement> PostAsync(string url, object? body, HttpStatusCode expected = HttpStatusCode.OK)
    {
        var res = await RawPostAsync(url, body);
        return await Read(res, expected);
    }

    public async Task<JsonElement> PutAsync(string url, object? body, HttpStatusCode expected = HttpStatusCode.OK)
    {
        var req = new HttpRequestMessage(HttpMethod.Put, url) { Content = JsonContent.Create(body, options: Json) };
        req.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        return await Read(await Http.SendAsync(req), expected);
    }

    public async Task<JsonElement> DeleteAsync(string url, HttpStatusCode expected = HttpStatusCode.NoContent)
    {
        var req = new HttpRequestMessage(HttpMethod.Delete, url);
        req.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        return await Read(await Http.SendAsync(req), expected);
    }

    public static async Task<JsonElement> Read(HttpResponseMessage res, HttpStatusCode expected)
    {
        var text = await res.Content.ReadAsStringAsync();
        if (res.StatusCode != expected)
            throw new Xunit.Sdk.XunitException($"Expected {expected} but got {(int)res.StatusCode} {res.StatusCode}: {text}");
        return string.IsNullOrEmpty(text) ? default : JsonDocument.Parse(text).RootElement.Clone();
    }
}

public static class FixtureApiExtensions
{
    public static ApiClient NewUser(this PostgresFixture fx) =>
        new(fx.Factory.CreateClient(), $"{Guid.NewGuid():N}@finwell.test");

    public static long Cents(this JsonElement e, string property) => e.GetProperty(property).GetInt64();

    public static Guid Id(this JsonElement e) => e.GetProperty("id").GetGuid();
}
