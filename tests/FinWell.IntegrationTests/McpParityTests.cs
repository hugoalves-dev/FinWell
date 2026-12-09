using System.Text.Json;
using FinWell.IntegrationTests.Infrastructure;
using Microsoft.Extensions.Logging.Abstractions;
using ModelContextProtocol.Client;
using static FinWell.IntegrationTests.AccountsAndTransactionsTests;

namespace FinWell.IntegrationTests;

/// <summary>
/// Tools that close the gap with the REST API: one behavior check per write tool, and every result is validated
/// against the tool's own outputSchema (strict clients reject mismatches after the write already happened).
/// </summary>
[Collection("db")]
public class McpParityTests(PostgresFixture fx)
{
    private sealed class Session(McpClient client, IReadOnlyDictionary<string, JsonElement?> schemas) : IAsyncDisposable
    {
        public async Task<JsonElement> Call(string tool, Dictionary<string, object?>? args = null)
        {
            var result = await client.CallToolAsync(tool, args ?? new Dictionary<string, object?>());
            Assert.True(result.IsError != true, $"{tool}: {string.Join(" ", result.Content.OfType<ModelContextProtocol.Protocol.TextContentBlock>().Select(c => c.Text))}");
            var value = JsonSerializer.SerializeToElement(result.StructuredContent);
            var errors = new List<string>();
            McpOutputSchemaTests.Validate(schemas[tool]!.Value, value, "$", errors);
            Assert.True(errors.Count == 0, $"{tool}: {string.Join("; ", errors)}");
            return value;
        }

        public async Task CallError(string tool, Dictionary<string, object?> args)
        {
            var result = await client.CallToolAsync(tool, args);
            Assert.True(result.IsError, $"{tool} should have failed");
        }

        public ValueTask DisposeAsync() => client.DisposeAsync();
    }

    private async Task<Session> Connect(string email)
    {
        var http = fx.Factory.CreateClient();
        var transport = new HttpClientTransport(new HttpClientTransportOptions
        {
            Endpoint = new Uri(http.BaseAddress!, "/mcp"),
            TransportMode = HttpTransportMode.StreamableHttp,
            AdditionalHeaders = new Dictionary<string, string> { ["X-Dev-User"] = email },
        }, http, NullLoggerFactory.Instance, ownsHttpClient: false);
        var client = await McpClient.CreateAsync(transport, null, NullLoggerFactory.Instance);
        var schemas = (await client.ListToolsAsync()).ToDictionary(t => t.Name, t => t.ProtocolTool.OutputSchema);
        return new Session(client, schemas);
    }

    private static Dictionary<string, object?> Args(params (string Key, object? Value)[] pairs) => pairs.ToDictionary(p => p.Key, p => p.Value);

    private static IEnumerable<JsonElement> Items(JsonElement list) => list.GetProperty("items").EnumerateArray();

    [Fact]
    public async Task ReverseAndAdjust_AreTraceable_WithMcpSourceAndAudit()
    {
        var api = fx.NewUser();
        var acc = await CreateAccount(api, "Conta", 100000);
        var food = await CategoryId(api, "Alimentação");
        var tx = await api.PostAsync("/api/v1/transactions", new { kind = "Expense", accountId = acc, amountCents = 4590, occurredOn = "2026-12-01", description = "Padaria", categoryId = food },
            System.Net.HttpStatusCode.Created);
        await using var mcp = await Connect(api.Email);

        var detail = await mcp.Call("get_transaction", Args(("transactionId", tx.Id())));
        Assert.Equal("Posted", detail.GetProperty("status").GetString());
        var reversal = await mcp.Call("reverse_transaction", Args(("transactionId", tx.Id()), ("reason", "Lançado em duplicidade")));
        Assert.Equal("Mcp", reversal.GetProperty("source").GetString());
        Assert.Equal(tx.Id(), reversal.GetProperty("reversalOfTransactionId").GetGuid());
        Assert.Equal("Reversed", (await mcp.Call("get_transaction", Args(("transactionId", tx.Id())))).GetProperty("status").GetString());
        Assert.Equal(100000, (await mcp.Call("get_account_balance", Args(("accountId", acc)))).Cents("balanceCents"));
        await mcp.CallError("reverse_transaction", Args(("transactionId", tx.Id()), ("reason", "de novo")));

        var check = await mcp.Call("reconcile_account_balance", Args(("accountId", acc), ("statementDate", "2026-12-01"), ("statementBalanceCents", 98000)));
        Assert.Equal(-2000, check.Cents("differenceCents"));
        Assert.False(check.GetProperty("matches").GetBoolean());
        Assert.Equal(100000, (await mcp.Call("get_account_balance", Args(("accountId", acc)))).Cents("balanceCents"));

        var adjust = await mcp.Call("adjust_account_balance", Args(("accountId", acc), ("targetBalanceCents", 98000), ("date", "2026-12-01"), ("reason", "Tarifa não lançada")));
        Assert.Equal("Mcp", adjust.GetProperty("source").GetString());
        Assert.Equal(-2000, adjust.Cents("amountCents"));
        Assert.True((await mcp.Call("reconcile_account_balance", Args(("accountId", acc), ("statementDate", "2026-12-01"), ("statementBalanceCents", 98000)))).GetProperty("matches").GetBoolean());

        var audit = await api.GetAsync("/api/v1/audit?take=50");
        Assert.Contains(audit.EnumerateArray(), a => a.GetProperty("actor").GetString()!.StartsWith("mcp:") && a.GetProperty("operation").GetString() == "transaction.reverse");
        Assert.Contains(audit.EnumerateArray(), a => a.GetProperty("actor").GetString()!.StartsWith("mcp:") && a.GetProperty("operation").GetString() == "account.adjust");
    }

    [Fact]
    public async Task CardCorrections_CancelConfirmAdjustAndUpdate()
    {
        var api = fx.NewUser();
        var card = await CardsTests.CreateCard(api);
        var cat = await CategoryId(api, "Compras");
        await using var mcp = await Connect(api.Email);

        var bought = await mcp.Call("create_card_purchase", Args(("cardId", card), ("purchasedOn", "2026-12-05"), ("totalCents", 60000), ("installmentCount", 3), ("description", "Fone"), ("categoryId", cat)));
        var planned = await mcp.Call("create_card_purchase", Args(("cardId", card), ("purchasedOn", "2026-12-10"), ("totalCents", 20000), ("installmentCount", 1), ("description", "Tênis"), ("categoryId", cat), ("planned", true)));

        var plannedList = await mcp.Call("list_card_purchases", Args(("cardId", card), ("status", "Planned")));
        Assert.Equal(planned.Id(), Items(plannedList).Single().Id());
        Assert.Equal(3, (await mcp.Call("get_card_purchase", Args(("purchaseId", bought.Id())))).GetProperty("installments").GetArrayLength());

        var confirmed = await mcp.Call("confirm_planned_purchase", Args(("purchaseId", planned.Id())));
        Assert.Equal("Confirmed", confirmed.GetProperty("status").GetString());
        Assert.Equal(80000, (await api.GetAsync($"/api/v1/cards/{card}")).Cents("debtCents"));

        var cancelled = await mcp.Call("cancel_card_purchase", Args(("purchaseId", bought.Id()), ("reason", "Devolvido na loja")));
        Assert.Equal("Cancelled", cancelled.GetProperty("status").GetString());
        Assert.Equal(20000, (await api.GetAsync($"/api/v1/cards/{card}")).Cents("debtCents"));
        var reversal = (await api.GetAsync($"/api/v1/transactions?accountId={(await api.GetAsync($"/api/v1/cards/{card}")).GetProperty("accountId").GetGuid()}"))
            .GetProperty("items").EnumerateArray().Single(t => t.GetProperty("description").GetString() == "Cancelamento: Fone");
        Assert.Equal("Mcp", reversal.GetProperty("source").GetString());

        var statement = (await api.GetAsync($"/api/v1/cards/{card}/statements")).EnumerateArray().First(s => s.GetProperty("totalCents").GetInt64() > 0);
        var iof = await mcp.Call("add_statement_adjustment", Args(("statementId", statement.Id()), ("kind", "Other"), ("amountCents", 380), ("description", "IOF"), ("date", "2026-12-12")));
        Assert.Equal(380, iof.Cents("amountCents"));
        var refund = await mcp.Call("add_statement_adjustment", Args(("statementId", statement.Id()), ("kind", "Refund"), ("amountCents", 1000), ("description", "Estorno parcial"), ("date", "2026-12-12")));
        Assert.Equal(-1000, refund.Cents("amountCents"));
        Assert.Equal(20000 + 380 - 1000, (await api.GetAsync($"/api/v1/cards/{card}")).Cents("debtCents"));

        var limit = await mcp.Call("set_card_issuer_limit", Args(("cardId", card), ("availableCents", 470000)));
        Assert.Equal(470000, limit.Cents("issuerAvailableLimitCents"));
        Assert.Equal("2026-12-01", limit.GetProperty("issuerAvailableLimitOn").GetString());

        var updated = await mcp.Call("update_card", Args(("cardId", card), ("limitCents", 800000), ("status", "Closed")));
        Assert.Equal(800000, updated.Cents("limitCents"));
        Assert.Equal("Closed", updated.GetProperty("status").GetString());
        Assert.Equal("Roxinho", updated.GetProperty("name").GetString());
        Assert.Equal("1234", updated.GetProperty("lastDigits").GetString());
    }

    [Fact]
    public async Task Occurrences_ConfirmSkipUpdate_AndScheduleUpdatePause()
    {
        var api = fx.NewUser();
        var acc = await CreateAccount(api, "Conta", 0);
        var salary = await CategoryId(api, "Salário");
        await using var mcp = await Connect(api.Email);
        var schedule = await mcp.Call("create_schedule", Args(("name", "Salário"), ("kind", "Income"), ("amountCents", 500000), ("accountId", acc),
            ("startDate", "2026-12-01"), ("dayOfMonth", 5), ("categoryId", salary)));

        Assert.Contains(Items(await mcp.Call("list_schedules")), s => s.Id() == schedule.Id());
        var expected = Items(await mcp.Call("list_occurrences", Args(("to", "2027-03-31"), ("status", "Expected")))).Where(o => o.GetProperty("scheduleId").GetGuid() == schedule.Id()).ToList();
        Assert.True(expected.Count >= 3);

        var confirmed = await mcp.Call("confirm_occurrence", Args(("occurrenceId", expected[0].Id()), ("amountCents", 512345), ("postedOn", "2026-12-04")));
        Assert.Equal("Confirmed", confirmed.GetProperty("status").GetString());
        var tx = await mcp.Call("get_transaction", Args(("transactionId", confirmed.GetProperty("transactionId").GetGuid())));
        Assert.Equal("Mcp", tx.GetProperty("source").GetString());
        Assert.Equal(512345, (await mcp.Call("get_account_balance", Args(("accountId", acc), ("asOf", "2026-12-31")))).Cents("balanceCents"));

        Assert.Equal("Skipped", (await mcp.Call("skip_occurrence", Args(("occurrenceId", expected[1].Id())))).GetProperty("status").GetString());
        var moved = await mcp.Call("update_occurrence", Args(("occurrenceId", expected[2].Id()), ("amountCents", 550000), ("expectedOn", expected[2].GetProperty("expectedOn").GetString())));
        Assert.True(moved.GetProperty("overridden").GetBoolean());
        Assert.Equal(550000, moved.Cents("amountCents"));

        var updated = await mcp.Call("update_schedule", Args(("scheduleId", schedule.Id()), ("amountCents", 520000), ("nthBusinessDay", 5)));
        Assert.Equal(520000, updated.Cents("amountCents"));
        Assert.Equal(5, updated.GetProperty("nthBusinessDay").GetInt32());
        Assert.Equal(JsonValueKind.Null, updated.GetProperty("dayOfMonth").ValueKind);
        Assert.Equal("Salário", updated.GetProperty("name").GetString());

        var paused = await mcp.Call("pause_schedule", Args(("scheduleId", schedule.Id())));
        Assert.True(paused.GetProperty("paused").GetBoolean());
        Assert.DoesNotContain(Items(await mcp.Call("list_occurrences", Args(("from", "2026-12-02"), ("status", "Expected")))),
            o => o.GetProperty("scheduleId").GetGuid() == schedule.Id());
        Assert.False((await mcp.Call("pause_schedule", Args(("scheduleId", schedule.Id()), ("paused", false)))).GetProperty("paused").GetBoolean());
    }

    [Fact]
    public async Task Reservations_Budget_AndGoals()
    {
        var api = fx.NewUser();
        await CreateAccount(api, "Conta", 100000);
        var market = await CategoryId(api, "Mercado");
        var leisure = await CategoryId(api, "Lazer");
        await using var mcp = await Connect(api.Email);

        await mcp.Call("allocate_reservation", Args(("kind", "Category"), ("targetId", market), ("amountCents", 20000)));
        await mcp.Call("move_reservation", Args(("fromKind", "Category"), ("fromTargetId", market), ("toKind", "Category"), ("toTargetId", leisure), ("amountCents", 5000)));
        var released = await mcp.Call("release_reservation", Args(("kind", "Category"), ("targetId", market), ("amountCents", 5000)));
        Assert.Equal(10000, released.Cents("balanceCents"));
        var reservations = await mcp.Call("list_reservations");
        Assert.Equal(15000, reservations.Cents("totalReservedCents"));
        Assert.Equal(reservations.Cents("freeCashCents") - 15000, reservations.Cents("freeCashAfterReservationsCents"));
        await mcp.CallError("release_reservation", Args(("kind", "Category"), ("targetId", leisure), ("amountCents", 999999)));

        var line = await mcp.Call("set_budget_line", Args(("month", "2026-12"), ("categoryId", market), ("plannedCents", 80000)));
        Assert.Equal(80000, line.Cents("plannedCents"));
        Assert.Equal("Envelope", (await mcp.Call("set_budget_mode", Args(("month", "2026-12"), ("mode", "Envelope")))).GetProperty("mode").GetString());
        var copied = await mcp.Call("copy_previous_budget", Args(("month", "2027-01")));
        Assert.Equal("Envelope", copied.GetProperty("mode").GetString());
        Assert.Equal(80000, copied.GetProperty("lines").EnumerateArray().Single(l => l.GetProperty("categoryId").GetGuid() == market).Cents("plannedCents"));

        var goal = await mcp.Call("create_goal", Args(("name", "Reserva de emergência"), ("kind", "Emergency"), ("targetCents", 600000)));
        Assert.Equal(10000, (await mcp.Call("contribute_to_goal", Args(("goalId", goal.Id()), ("amountCents", 10000)))).Cents("reservedCents"));
        Assert.Equal(7000, (await mcp.Call("withdraw_from_goal", Args(("goalId", goal.Id()), ("amountCents", 3000)))).Cents("reservedCents"));
        var updatedGoal = await mcp.Call("update_goal", Args(("goalId", goal.Id()), ("targetCents", 900000), ("targetDate", "2027-12-31")));
        Assert.Equal(900000, updatedGoal.Cents("targetCents"));
        Assert.Equal("Reserva de emergência", updatedGoal.GetProperty("name").GetString());
        Assert.Equal(7000, updatedGoal.Cents("reservedCents"));
    }

    [Fact]
    public async Task CategoriesAndAccounts_CreateUpdateArchive()
    {
        var api = fx.NewUser();
        var acc = await CreateAccount(api, "Conta antiga", 0);
        await using var mcp = await Connect(api.Email);

        var pets = await mcp.Call("create_category", Args(("name", "Pets"), ("kind", "Expense"), ("policy", "MonthlyCap")));
        Assert.Equal("MonthlyCap", pets.GetProperty("policy").GetString());
        var renamed = await mcp.Call("update_category", Args(("categoryId", pets.Id()), ("name", "Pet"), ("rollover", true)));
        Assert.Equal("Pet", renamed.GetProperty("name").GetString());
        Assert.True(renamed.GetProperty("rollover").GetBoolean());
        Assert.Equal("MonthlyCap", renamed.GetProperty("policy").GetString());
        Assert.Equal("Expense", renamed.GetProperty("kind").GetString());
        Assert.True((await mcp.Call("update_category", Args(("categoryId", pets.Id()), ("archived", true)))).GetProperty("archived").GetBoolean());

        var archived = await mcp.Call("archive_account", Args(("accountId", acc)));
        Assert.True(archived.GetProperty("archived").GetBoolean());
        Assert.DoesNotContain(Items(await mcp.Call("list_accounts")), a => a.Id() == acc);
        Assert.Equal(0, (await mcp.Call("get_account_balance", Args(("accountId", acc)))).Cents("balanceCents"));
        Assert.False((await mcp.Call("archive_account", Args(("accountId", acc), ("archived", false)))).GetProperty("archived").GetBoolean());
    }

    [Fact]
    public async Task Loans_CreateAndPay_AndReports()
    {
        var api = fx.NewUser();
        var acc = await CreateAccount(api, "Conta", 300000);
        await using var mcp = await Connect(api.Email);

        var installments = Enumerable.Range(1, 3).Select(n => new Dictionary<string, object?>
        {
            ["number"] = n, ["dueDate"] = new DateOnly(2026, 12, 15).AddMonths(n - 1).ToString("yyyy-MM-dd"), ["amountCents"] = 100000,
            ["principalCents"] = 90000, ["interestCents"] = 10000,
        }).ToArray();
        var loan = await mcp.Call("create_loan", Args(("name", "Carro"), ("startDate", "2026-11-15"), ("installments", installments), ("outstandingCents", 270000), ("lender", "Banco X")));
        Assert.Equal(3, loan.GetProperty("totalCount").GetInt32());
        Assert.Contains(Items(await mcp.Call("list_loans")), l => l.Id() == loan.Id());

        var paid = await mcp.Call("pay_loan_installment", Args(("loanId", loan.Id()), ("installmentNumber", 1), ("fromAccountId", acc), ("paidOn", "2026-12-15")));
        Assert.Equal(1, paid.GetProperty("paidCount").GetInt32());
        Assert.Equal(180000, paid.Cents("outstandingCents"));
        Assert.True((await mcp.Call("get_loan", Args(("loanId", loan.Id())))).GetProperty("installments")[0].GetProperty("paid").GetBoolean());
        var payment = Items(await mcp.Call("list_transactions", Args(("accountId", acc)))).Single(t => t.GetProperty("kind").GetString() == "LoanPayment");
        Assert.Equal("Mcp", payment.GetProperty("source").GetString());
        await mcp.CallError("pay_loan_installment", Args(("loanId", loan.Id()), ("installmentNumber", 1), ("fromAccountId", acc), ("paidOn", "2026-12-15")));

        var report = await mcp.Call("get_income_expense_report", Args(("from", "2026-12-01"), ("to", "2026-12-31")));
        Assert.Equal(10000, report.GetProperty("result").Cents("expenseCents"));
        await mcp.Call("get_spending_by_category", Args(("from", "2026-12-01"), ("to", "2026-12-31")));
        await mcp.CallError("get_spending_by_category", Args(("from", "2026-12-31"), ("to", "2026-12-01")));
    }

    [Fact]
    public async Task ReadOnlyMode_KeepsNewReadsAndHidesNewWrites()
    {
        await using var factory = fx.Factory.WithWebHostBuilder(b => b.UseSetting("Mcp:AllowWrites", "false"));
        var http = factory.CreateClient();
        var transport = new HttpClientTransport(new HttpClientTransportOptions
        {
            Endpoint = new Uri(http.BaseAddress!, "/mcp"),
            TransportMode = HttpTransportMode.StreamableHttp,
            AdditionalHeaders = new Dictionary<string, string> { ["X-Dev-User"] = $"{Guid.NewGuid():N}@finwell.test" },
        }, http, NullLoggerFactory.Instance, ownsHttpClient: false);
        await using var client = await McpClient.CreateAsync(transport, null, NullLoggerFactory.Instance);
        var tools = await client.ListToolsAsync();
        Assert.All(tools, t => Assert.True(t.ProtocolTool.Annotations?.ReadOnlyHint, t.Name));
        Assert.Contains(tools, t => t.Name == "reconcile_account_balance");
        Assert.DoesNotContain(tools, t => t.Name == "reverse_transaction");
    }
}
