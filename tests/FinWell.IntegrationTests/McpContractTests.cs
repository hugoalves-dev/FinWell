using System.Text.Json;
using FinWell.IntegrationTests.Infrastructure;
using Microsoft.Extensions.Logging.Abstractions;
using ModelContextProtocol.Client;

namespace FinWell.IntegrationTests;

/// <summary>Tool contracts: only supported values are offered, inputs carry their limits and every tool has a readable title.</summary>
[Collection("db")]
public class McpContractTests(PostgresFixture fx)
{
    private async Task<IDictionary<string, McpClientTool>> Tools()
    {
        var http = fx.Factory.CreateClient();
        var transport = new HttpClientTransport(new HttpClientTransportOptions
        {
            Endpoint = new Uri(http.BaseAddress!, "/mcp"),
            TransportMode = HttpTransportMode.StreamableHttp,
            AdditionalHeaders = new Dictionary<string, string> { ["X-Dev-User"] = $"{Guid.NewGuid():N}@finwell.test" },
        }, http, NullLoggerFactory.Instance, ownsHttpClient: false);
        var client = await McpClient.CreateAsync(transport, null, NullLoggerFactory.Instance);
        return (await client.ListToolsAsync()).ToDictionary(t => t.Name);
    }

    private static JsonElement Input(McpClientTool tool, string parameter) =>
        tool.ProtocolTool.InputSchema.GetProperty("properties").GetProperty(parameter);

    private static string[] Enum(McpClientTool tool, string parameter) =>
        Input(tool, parameter).GetProperty("enum").EnumerateArray().Select(e => e.GetString()!).ToArray();

    [Fact]
    public async Task WriteTools_OfferOnlySupportedKinds()
    {
        var tools = await Tools();
        Assert.Equal(["Income", "Expense"], Enum(tools["create_transaction"], "kind"));
        Assert.Equal(["Checking", "Savings", "Wallet", "Benefit", "OtherAsset"], Enum(tools["create_account"], "kind"));
    }

    [Fact]
    public async Task Inputs_DeclareTheirLimits()
    {
        var tools = await Tools();
        var card = tools["create_card"];
        Assert.Equal(1, Input(card, "closingDay").GetProperty("minimum").GetInt32());
        Assert.Equal(31, Input(card, "closingDay").GetProperty("maximum").GetInt32());
        Assert.Equal(1, Input(card, "limitCents").GetProperty("minimum").GetInt64());
        Assert.True(Input(card, "lastDigits").TryGetProperty("pattern", out _));
        Assert.Equal(1, Input(tools["create_transaction"], "amountCents").GetProperty("minimum").GetInt64());
        Assert.Equal(1, Input(tools["pay_statement"], "amountCents").GetProperty("minimum").GetInt64());
        Assert.Equal(1, Input(tools["create_card_purchase"], "installmentCount").GetProperty("minimum").GetInt32());
        Assert.Equal(23, Input(tools["create_schedule"], "nthBusinessDay").GetProperty("maximum").GetInt32());
        Assert.True(Input(tools["preview_statement_import"], "statementMonth").TryGetProperty("pattern", out _));
    }

    [Fact]
    public async Task EveryTool_HasAHumanReadableTitle()
    {
        var tools = await Tools();
        Assert.All(tools.Values, t => Assert.False(string.IsNullOrWhiteSpace(t.ProtocolTool.Title), t.Name));
    }

    [Fact]
    public async Task Descriptions_StateWhatTheToolDoesNotDo()
    {
        var tools = await Tools();
        Assert.Contains("não movimenta dinheiro", tools["pay_statement"].Description);
        Assert.Contains("planned", tools["create_card_purchase"].Description);
        Assert.Contains("confira", tools["review_imported_records"].Description, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("prévia", tools["preview_statement_import"].Description);
        Assert.Contains("nthBusinessDay", tools["create_schedule"].Description);
    }
}
