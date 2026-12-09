using System.Text.Json;
using FinWell.IntegrationTests.Infrastructure;
using Microsoft.Extensions.Logging.Abstractions;
using ModelContextProtocol.Client;
using static FinWell.IntegrationTests.AccountsAndTransactionsTests;

namespace FinWell.IntegrationTests;

/// <summary>
/// Strict MCP clients (Cloudflare MCP portal, ChatGPT) validate structuredContent against the tool's outputSchema and
/// answer -32602 when it does not match — after the server already applied the write. Every result must match.
/// </summary>
[Collection("db")]
public class McpOutputSchemaTests(PostgresFixture fx)
{
    private const string BankOfx = """
        OFXHEADER:100
        <OFX><BANKMSGSRSV1><STMTTRNRS><STMTRS><BANKTRANLIST>
        <STMTTRN><TRNTYPE>DEBIT<DTPOSTED>20261201<TRNAMT>-12.50<FITID>sch-1<MEMO>Padaria</STMTTRN>
        </BANKTRANLIST></STMTRS></STMTTRNRS></BANKMSGSRSV1></OFX>
        """;

    [Fact]
    public async Task ToolResultsWithNullFields_MatchTheirOutputSchema()
    {
        var api = fx.NewUser();
        var http = fx.Factory.CreateClient();
        var transport = new HttpClientTransport(new HttpClientTransportOptions
        {
            Endpoint = new Uri(http.BaseAddress!, "/mcp"),
            TransportMode = HttpTransportMode.StreamableHttp,
            AdditionalHeaders = new Dictionary<string, string> { ["X-Dev-User"] = api.Email },
        }, http, NullLoggerFactory.Instance, ownsHttpClient: false);
        await using var client = await McpClient.CreateAsync(transport, null, NullLoggerFactory.Instance);
        var schemas = (await client.ListToolsAsync()).ToDictionary(t => t.Name, t => t.ProtocolTool.OutputSchema);

        async Task<JsonElement> Call(string tool, Dictionary<string, object?> args)
        {
            var result = await client.CallToolAsync(tool, args);
            Assert.NotEqual(true, result.IsError);
            var value = JsonSerializer.SerializeToElement(result.StructuredContent);
            var errors = new List<string>();
            Validate(schemas[tool]!.Value, value, "$", errors);
            Assert.True(errors.Count == 0, $"{tool}: {string.Join("; ", errors)}");
            return value;
        }

        var account = await Call("create_account", new() { ["name"] = "Conta", ["kind"] = "Checking" });
        await Call("create_card", new() { ["name"] = "Nubank", ["issuer"] = "Nubank", ["limitCents"] = 100000, ["closingDay"] = 3, ["dueDay"] = 10 });
        await Call("list_accounts", new());
        await Call("get_card_overview", new());
        await Call("list_pending_imports", new());
        await Call("preview_statement_import", new() { ["accountId"] = account.GetProperty("id").GetGuid(), ["content"] = BankOfx });
    }

    [Fact]
    public async Task CreateCard_TreatsBlankLastDigitsAsMissing()
    {
        var api = fx.NewUser();
        var card = await api.PostAsync("/api/v1/cards", new { name = "Nubank", issuer = "Nubank", limitCents = 100000, closingDay = 3, dueDay = 10, lastDigits = "" }, System.Net.HttpStatusCode.Created);
        Assert.Equal(JsonValueKind.Null, card.GetProperty("lastDigits").ValueKind);
    }

    internal static void Validate(JsonElement schema, JsonElement value, string path, List<string> errors)
    {
        if (schema.TryGetProperty("type", out var type))
        {
            var types = type.ValueKind == JsonValueKind.Array ? type.EnumerateArray().Select(t => t.GetString()!).ToArray() : [type.GetString()!];
            var actual = value.ValueKind switch
            {
                JsonValueKind.Object => "object", JsonValueKind.Array => "array", JsonValueKind.String => "string",
                JsonValueKind.True or JsonValueKind.False => "boolean", JsonValueKind.Null => "null",
                JsonValueKind.Number => value.TryGetInt64(out _) ? "integer" : "number", _ => "undefined",
            };
            if (!types.Contains(actual) && !(actual == "integer" && types.Contains("number")))
            {
                errors.Add($"{path}: expected {string.Join("|", types)}, got {actual}");
                return;
            }
        }
        if (schema.TryGetProperty("enum", out var values) && value.ValueKind != JsonValueKind.Null
            && !values.EnumerateArray().Any(v => v.ToString() == value.ToString()))
            errors.Add($"{path}: '{value}' is not in enum");
        if (value.ValueKind == JsonValueKind.Object)
        {
            if (schema.TryGetProperty("required", out var required))
                foreach (var name in required.EnumerateArray().Select(r => r.GetString()!))
                    if (!value.TryGetProperty(name, out _)) errors.Add($"{path}.{name}: required property missing");
            if (schema.TryGetProperty("properties", out var props))
                foreach (var prop in props.EnumerateObject())
                    if (value.TryGetProperty(prop.Name, out var child)) Validate(prop.Value, child, $"{path}.{prop.Name}", errors);
        }
        if (value.ValueKind == JsonValueKind.Array && schema.TryGetProperty("items", out var items))
        {
            var i = 0;
            foreach (var item in value.EnumerateArray()) Validate(items, item, $"{path}[{i++}]", errors);
        }
    }
}
