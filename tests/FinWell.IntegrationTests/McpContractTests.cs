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
        Input(tool, parameter).GetProperty("enum").EnumerateArray().Where(e => e.ValueKind != JsonValueKind.Null).Select(e => e.GetString()!).ToArray();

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

    [Fact]
    public async Task NewTools_OfferOnlySupportedValues()
    {
        var tools = await Tools();
        Assert.Equal(["Credit", "Refund", "Fee", "Interest", "Fine", "RevolvingCredit", "Other"], Enum(tools["add_statement_adjustment"], "kind"));
        Assert.Equal(["Planned", "Confirmed", "Cancelled"], Enum(tools["list_card_purchases"], "status"));
        Assert.Equal(["Active", "Blocked", "Closed"], Enum(tools["update_card"], "status"));
        Assert.Equal(["Simple", "Envelope", "StrictZbb"], Enum(tools["set_budget_mode"], "mode"));
        Assert.Equal(["All", "Following"], Enum(tools["update_schedule"], "scope"));
        Assert.Equal(["Income", "Expense"], Enum(tools["create_category"], "kind"));
        Assert.Equal(["Category", "Goal", "Statement"], Enum(tools["move_reservation"], "toKind"));
        Assert.Equal(["Emergency", "Maintenance", "Purchase", "Other"], Enum(tools["create_goal"], "kind"));
    }

    [Fact]
    public async Task NewTools_DeclareTheirLimits()
    {
        var tools = await Tools();
        Assert.Equal(1, Input(tools["add_statement_adjustment"], "amountCents").GetProperty("minimum").GetInt64());
        Assert.Equal(0, Input(tools["set_budget_line"], "plannedCents").GetProperty("minimum").GetInt64());
        Assert.True(Input(tools["set_budget_line"], "month").TryGetProperty("pattern", out _));
        Assert.True(Input(tools["copy_previous_budget"], "month").TryGetProperty("pattern", out _));
        Assert.Equal(1, Input(tools["reverse_transaction"], "reason").GetProperty("minLength").GetInt32());
        Assert.Equal(200, Input(tools["reverse_transaction"], "reason").GetProperty("maxLength").GetInt32());
        Assert.Equal(1, Input(tools["create_loan"], "installments").GetProperty("minItems").GetInt32());
        Assert.Equal(31, Input(tools["update_card"], "closingDay").GetProperty("maximum").GetInt32());
        Assert.Equal(23, Input(tools["update_schedule"], "nthBusinessDay").GetProperty("maximum").GetInt32());
        Assert.Equal(1, Input(tools["contribute_to_goal"], "amountCents").GetProperty("minimum").GetInt64());
    }

    [Fact]
    public async Task Annotations_MatchWhatEachToolDoes()
    {
        var tools = await Tools();
        string[] undo = ["reverse_transaction", "cancel_card_purchase", "archive_account"];
        foreach (var name in undo)
        {
            Assert.True(tools[name].ProtocolTool.Annotations?.DestructiveHint, name);
            Assert.Contains("Nada é apagado", tools[name].Description);
        }
        Assert.All(tools.Values.Where(t => !undo.Contains(t.Name)), t => Assert.NotEqual(true, t.ProtocolTool.Annotations?.DestructiveHint));
        string[] reads = ["get_account_balance", "get_transaction", "list_card_purchases", "get_card_purchase", "list_schedules", "list_occurrences",
            "list_reservations", "list_loans", "get_loan", "get_income_expense_report", "get_spending_by_category", "reconcile_account_balance"];
        Assert.All(reads, r => Assert.True(tools[r].ProtocolTool.Annotations?.ReadOnlyHint, r));
        Assert.All(tools.Values.Where(t => t.ProtocolTool.Annotations?.ReadOnlyHint != true && t.Name != "preview_statement_import"),
            t => Assert.Contains("confirmar explicitamente", t.Description));
    }
}
