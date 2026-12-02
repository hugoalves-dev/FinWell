using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FinWell.Application.Abstractions;
using FinWell.Application.Model;
using FinWell.Infrastructure.Integrations.Pluggy;
using FinWell.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static FinWell.IntegrationTests.AccountsAndTransactionsTests;
using static FinWell.IntegrationTests.CardsTests;

namespace FinWell.IntegrationTests;

[Collection("db")]
public class ImportsTests(PostgresFixture fx)
{
    private const string BankCsv = """
        Data;Descrição;Valor
        01/12/2026;PADARIA PAO QUENTE;-12,50
        01/12/2026;PADARIA PAO QUENTE;-12,50
        02/12/2026;SALARIO ACME;3.000,00
        """;

    private static readonly object BankMapping = new { delimiter = ";", hasHeader = true, dateColumn = "Data", dateFormat = "dd/MM/yyyy", descriptionColumn = "Descrição", amountColumn = "Valor", decimalSeparator = "," };

    private static async Task<JsonElement> Import(ApiClient api, Guid account, string csv, object? mapping = null, string? preset = null, string? statementMonth = null)
    {
        var preview = await api.PostAsync("/api/v1/imports/preview", new { accountId = account, csvText = csv, mapping = mapping ?? BankMapping, preset, fileName = "extrato.csv", statementMonth });
        return await api.PostAsync($"/api/v1/imports/{preview.Id()}/confirm", new { });
    }

    private static async Task<JsonElement[]> Pending(ApiClient api) =>
        (await api.GetAsync("/api/v1/reconciliation")).GetProperty("items").EnumerateArray().ToArray();

    [Fact]
    public async Task AC15_ReimportingSameCsv_CreatesNothingNew_IdenticalRowsCountedSeparately()
    {
        var api = fx.NewUser();
        var acc = await CreateAccount(api, "Conta", 10000);
        var first = await Import(api, acc, BankCsv);
        Assert.Equal(3, first.GetProperty("newCount").GetInt32());

        var preview = await api.PostAsync("/api/v1/imports/preview", new { accountId = acc, csvText = BankCsv, mapping = BankMapping });
        Assert.All(preview.GetProperty("rows").EnumerateArray(), r => Assert.True(r.GetProperty("alreadyImported").GetBoolean()));
        var second = await api.PostAsync($"/api/v1/imports/{preview.Id()}/confirm", new { });
        Assert.Equal(0, second.GetProperty("newCount").GetInt32());
        Assert.Equal(3, (await Pending(api)).Length);
        Assert.Equal(10000, (await api.GetAsync($"/api/v1/accounts/{acc}/balance")).Cents("balanceCents"));
    }

    [Fact]
    public async Task Reconciliation_LinkDoesNotDuplicate_CreateAndIgnoreWork()
    {
        var api = fx.NewUser();
        var acc = await CreateAccount(api, "Conta", 10000);
        var food = await CategoryId(api, "Alimentação");
        var existing = await api.PostAsync("/api/v1/transactions", new { kind = "Expense", accountId = acc, amountCents = 1250, occurredOn = "2026-12-01", description = "Padaria", categoryId = food }, HttpStatusCode.Created);
        await Import(api, acc, BankCsv);

        var items = await Pending(api);
        var bakery = items.Where(i => i.Cents("amountCents") == -1250).ToArray();
        var suggestion = bakery[0].GetProperty("suggestions").EnumerateArray().First();
        Assert.Equal("Transaction", suggestion.GetProperty("type").GetString());
        Assert.Equal(existing.Id(), suggestion.GetProperty("targetId").GetGuid());
        var salary = items.Single(i => i.Cents("amountCents") == 300000);
        var salaryCat = await CategoryId(api, "Salário");

        await api.PostAsync("/api/v1/reconciliation/approve", new
        {
            items = new object[]
            {
                new { recordId = bakery[0].Id(), action = "Link", targetType = "Transaction", targetId = existing.Id() },
                new { recordId = bakery[1].Id(), action = "Ignore" },
                new { recordId = salary.Id(), action = "Create", categoryId = salaryCat },
            },
        });
        Assert.Empty(await Pending(api));
        Assert.Equal(10000 - 1250 + 300000, (await api.GetAsync($"/api/v1/accounts/{acc}/balance?asOf=2026-12-31")).Cents("balanceCents"));
    }

    [Fact]
    public async Task ImportedCardInstallment_LinksToExistingInstallment_WithoutDuplicatingDebt()
    {
        var api = fx.NewUser();
        var card = await CreateCard(api);
        await Purchase(api, card, 120000, 6);
        var cardDto = await api.GetAsync($"/api/v1/cards/{card}");
        var cardAccount = cardDto.GetProperty("accountId").GetGuid();
        await Import(api, cardAccount, """
            Data;Descrição;Valor
            05/12/2026;LOJA NOTEBOOK PARC 01/06;-200,00
            """, statementMonth: "2027-01");
        var item = (await Pending(api)).Single();
        var suggestion = item.GetProperty("suggestions").EnumerateArray().First(s => s.GetProperty("type").GetString() == "Installment");
        await api.PostAsync("/api/v1/reconciliation/approve", new
        {
            items = new[] { new { recordId = item.Id(), action = "Link", targetType = "Installment", targetId = suggestion.GetProperty("targetId").GetGuid() } },
        });
        Assert.Equal(120000, (await api.GetAsync($"/api/v1/cards/{card}")).Cents("debtCents"));
    }

    [Fact]
    public async Task BalanceReconciliation_ShowsDivergence()
    {
        var api = fx.NewUser();
        var acc = await CreateAccount(api, "Conta", 10000);
        var result = await api.PostAsync("/api/v1/reconciliation/balance", new { accountId = acc, statementDate = "2026-12-01", statementBalanceCents = 9500 });
        Assert.Equal(10000, result.Cents("ledgerBalanceCents"));
        Assert.Equal(-500, result.Cents("differenceCents"));
    }

    [Fact]
    public async Task ActualBudgetPreset_ParsesExport()
    {
        var api = fx.NewUser();
        var acc = await CreateAccount(api, "Conta");
        var preview = await api.PostAsync("/api/v1/imports/preview", new
        {
            accountId = acc, preset = "actual",
            csvText = "Account,Date,Payee,Notes,Category,Amount,Split_Amount,Cleared\nNubank,2026-11-30,\"Mercado, Centro\",,Food,-45.90,0,Cleared\n",
        });
        var row = preview.GetProperty("rows").EnumerateArray().Single();
        Assert.Equal(-4590, row.Cents("amountCents"));
        Assert.Equal("2026-11-30", row.GetProperty("date").GetString());
        Assert.Equal("Mercado, Centro", row.GetProperty("description").GetString());
    }

    [Fact]
    public async Task InvalidRows_AreReportedNotImported()
    {
        var api = fx.NewUser();
        var acc = await CreateAccount(api, "Conta");
        var preview = await api.PostAsync("/api/v1/imports/preview", new { accountId = acc, csvText = "Data;Descrição;Valor\n31/02/2026;X;-1,00\n01/12/2026;Y;abc\n", mapping = BankMapping });
        Assert.All(preview.GetProperty("rows").EnumerateArray(), r => Assert.False(string.IsNullOrEmpty(r.GetProperty("error").GetString())));
        var confirmed = await api.PostAsync($"/api/v1/imports/{preview.Id()}/confirm", new { });
        Assert.Equal(0, confirmed.GetProperty("newCount").GetInt32());
    }

    [Fact]
    public async Task PluggyWebhook_RequiresSecret_AndIsIdempotent()
    {
        var http = fx.Factory.CreateClient();
        var eventId = Guid.NewGuid().ToString();
        var body = new { @event = "transactions/created", eventId, itemId = "item-x" };
        var unauthorized = await http.PostAsJsonAsync("/webhooks/pluggy", body);
        Assert.Equal(HttpStatusCode.Unauthorized, unauthorized.StatusCode);

        for (var i = 0; i < 2; i++)
        {
            var req = new HttpRequestMessage(HttpMethod.Post, "/webhooks/pluggy") { Content = JsonContent.Create(body) };
            req.Headers.Add(PluggyOptions.DefaultWebhookHeader, "test-webhook-secret");
            Assert.Equal(HttpStatusCode.Accepted, (await http.SendAsync(req)).StatusCode);
        }
        var count = await fx.InWorkspaceAsync(Guid.Empty, sp => sp.GetRequiredService<IFinWellDb>().InboxMessages.CountAsync(m => m.EventId == eventId));
        Assert.Equal(1, count);
    }

    [Fact]
    public async Task InboxProcessor_ImportsProviderTransactionsForReview()
    {
        var api = fx.NewUser();
        var acc = await CreateAccount(api, "Conta");
        var itemId = $"item-{Guid.NewGuid():N}";
        await api.PostAsync("/api/v1/integrations/pluggy/connections", new { itemId, accountMap = new Dictionary<string, Guid> { ["pluggy-acc-1"] = acc } }, HttpStatusCode.Created);

        var fake = new FakePluggyClient();
        fake.Transactions["pluggy-acc-1"] =
        [
            new PluggyTransaction("tx-1", new DateOnly(2026, 11, 30), "UBER TRIP", -23.45m, null, null),
            new PluggyTransaction("tx-2", new DateOnly(2026, 12, 1), "PIX RECEBIDO", 150m, null, null),
        ];
        await using var scope = fx.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<IFinWellDb>();
        db.InboxMessages.Add(new InboxMessage { Provider = "pluggy", EventId = Guid.NewGuid().ToString(), PayloadJson = JsonSerializer.Serialize(new { @event = "transactions/created", itemId }) });
        await db.SaveChangesAsync();
        var processor = ActivatorUtilities.CreateInstance<PluggyInboxProcessor>(scope.ServiceProvider, (IPluggyClient)fake);
        await processor.RunAsync(scope.ServiceProvider, CancellationToken.None);
        await processor.RunAsync(scope.ServiceProvider, CancellationToken.None);

        var pending = await Pending(api);
        Assert.Equal(2, pending.Length);
        Assert.Contains(pending, p => p.Cents("amountCents") == -2345);
    }

    private sealed class FakePluggyClient : IPluggyClient
    {
        public Dictionary<string, List<PluggyTransaction>> Transactions { get; } = [];

        public Task<IReadOnlyList<PluggyTransaction>> ListTransactionsAsync(string accountId, DateOnly from, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<PluggyTransaction>>(Transactions.GetValueOrDefault(accountId) ?? []);

        public Task<string> CreateConnectTokenAsync(string? itemId, CancellationToken ct) => Task.FromResult("token");

        public Task DeleteItemAsync(string itemId, CancellationToken ct) => Task.CompletedTask;
    }
}
