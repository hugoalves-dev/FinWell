using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using FinWell.IntegrationTests.Infrastructure;
using Microsoft.Extensions.Logging.Abstractions;
using ModelContextProtocol.Client;

namespace FinWell.IntegrationTests;

/// <summary>
/// The SPA registers WebMCP tools from web/src/features/webmcp/tools.json. Their names, titles, descriptions and
/// inputSchemas must stay identical to the remote MCP tools, so the C# attributes remain the only source of truth.
/// Regenerate with FINWELL_UPDATE_WEBMCP=1 after changing one of these tools.
/// </summary>
[Collection("db")]
public class WebMcpContractTests(PostgresFixture fx)
{
    private static readonly string[] Exposed =
    [
        "get_financial_overview", "list_accounts", "list_transactions", "get_card_overview", "list_statements",
        "get_cashflow_forecast", "list_pending_imports", "preview_card_purchase", "simulate_cashflow",
    ];

    private static readonly JsonSerializerOptions Pretty = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    [Fact]
    public async Task WebMcpDefinitions_MatchTheRemoteMcpTools()
    {
        var http = fx.Factory.CreateClient();
        var transport = new HttpClientTransport(new HttpClientTransportOptions
        {
            Endpoint = new Uri(http.BaseAddress!, "/mcp"),
            TransportMode = HttpTransportMode.StreamableHttp,
            AdditionalHeaders = new Dictionary<string, string> { ["X-Dev-User"] = $"{Guid.NewGuid():N}@finwell.test" },
        }, http, NullLoggerFactory.Instance, ownsHttpClient: false);
        await using var client = await McpClient.CreateAsync(transport, null, NullLoggerFactory.Instance);
        var tools = (await client.ListToolsAsync()).ToDictionary(t => t.Name);

        var expected = new JsonArray(Exposed.Select(name =>
        {
            var t = tools[name].ProtocolTool;
            Assert.True(t.Annotations?.ReadOnlyHint, $"{name} must be read-only to be exposed without confirmation");
            return (JsonNode)new JsonObject
            {
                ["name"] = t.Name,
                ["title"] = t.Title,
                ["description"] = t.Description,
                ["inputSchema"] = JsonNode.Parse(t.InputSchema.GetRawText()),
            };
        }).ToArray());
        var expectedText = expected.ToJsonString(Pretty).ReplaceLineEndings("\n") + "\n";

        var path = Path.Combine(RepoRoot(), "web", "src", "features", "webmcp", "tools.json");
        if (Environment.GetEnvironmentVariable("FINWELL_UPDATE_WEBMCP") == "1")
            await File.WriteAllTextAsync(path, expectedText);

        Assert.True(File.Exists(path), $"{path} is missing; run the tests with FINWELL_UPDATE_WEBMCP=1.");
        var actual = (await File.ReadAllTextAsync(path)).ReplaceLineEndings("\n");
        Assert.True(expectedText == actual, "web/src/features/webmcp/tools.json is out of date; run the tests with FINWELL_UPDATE_WEBMCP=1.");
    }

    private static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "FinWell.slnx"))) return dir.FullName;
        throw new InvalidOperationException("Repository root (FinWell.slnx) not found.");
    }
}
