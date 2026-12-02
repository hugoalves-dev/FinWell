using System.Net;
using System.Text.Json;
using FinWell.IntegrationTests.Infrastructure;

namespace FinWell.IntegrationTests;

[Collection("db")]
public class AccountsAndTransactionsTests(PostgresFixture fx)
{
    internal static async Task<Guid> CreateAccount(ApiClient api, string name, long opening = 0, string kind = "Checking")
    {
        var acc = await api.PostAsync("/api/v1/accounts", new { name, kind, openingBalanceCents = opening, openingDate = "2026-11-30" }, HttpStatusCode.Created);
        return acc.Id();
    }

    internal static async Task<Guid> CategoryId(ApiClient api, string name)
    {
        var cats = await api.GetAsync("/api/v1/categories");
        return cats.EnumerateArray().First(c => c.GetProperty("name").GetString() == name).Id();
    }

    private static async Task<long> Balance(ApiClient api, Guid id, string asOf = "2026-12-31") =>
        (await api.GetAsync($"/api/v1/accounts/{id}/balance?asOf={asOf}")).Cents("balanceCents");

    [Fact]
    public async Task OpeningBalance_IsReflectedInBalance()
    {
        var api = fx.NewUser();
        var id = await CreateAccount(api, "Conta corrente", 100000);
        Assert.Equal(100000, await Balance(api, id));
    }

    [Fact]
    public async Task SplitExpense_ReducesCashAndHitsBothCategories()
    {
        var api = fx.NewUser();
        var acc = await CreateAccount(api, "Conta", 100000);
        var food = await CategoryId(api, "Alimentação");
        var home = await CategoryId(api, "Moradia");
        var tx = await api.PostAsync("/api/v1/transactions", new
        {
            kind = "Expense", accountId = acc, amountCents = 30000, occurredOn = "2026-12-01", description = "Mercado + gás",
            splits = new[] { new { categoryId = food, amountCents = 20000 }, new { categoryId = home, amountCents = 10000 } },
        }, HttpStatusCode.Created);
        Assert.Equal(-30000, tx.Cents("amountCents"));
        Assert.Equal(70000, await Balance(api, acc));
        var report = await api.GetAsync("/api/v1/reports/income-expense?from=2026-12-01&to=2026-12-31");
        Assert.Equal(30000, report.Cents("expenseCents"));
    }

    [Fact]
    public async Task SplitsNotMatchingAmount_AreRejected()
    {
        var api = fx.NewUser();
        var acc = await CreateAccount(api, "Conta", 1000);
        var food = await CategoryId(api, "Alimentação");
        await api.PostAsync("/api/v1/transactions", new
        {
            kind = "Expense", accountId = acc, amountCents = 300, occurredOn = "2026-12-01", description = "x",
            splits = new[] { new { categoryId = food, amountCents = 200 } },
        }, HttpStatusCode.UnprocessableEntity);
    }

    [Fact]
    public async Task InternalTransfer_DoesNotChangeConsolidatedIncomeOrExpense()
    {
        var api = fx.NewUser();
        var a = await CreateAccount(api, "A", 50000);
        var b = await CreateAccount(api, "B");
        await api.PostAsync("/api/v1/transfers", new { fromAccountId = a, toAccountId = b, amountCents = 20000, date = "2026-12-02", description = "Poupar" }, HttpStatusCode.Created);
        Assert.Equal(30000, await Balance(api, a));
        Assert.Equal(20000, await Balance(api, b));
        var report = await api.GetAsync("/api/v1/reports/income-expense?from=2026-12-01&to=2026-12-31");
        Assert.Equal(0, report.Cents("incomeCents"));
        Assert.Equal(0, report.Cents("expenseCents"));
    }

    [Fact]
    public async Task Reverse_RestoresBalance_AndMarksOriginal()
    {
        var api = fx.NewUser();
        var acc = await CreateAccount(api, "Conta", 10000);
        var cat = await CategoryId(api, "Lazer");
        var tx = await api.PostAsync("/api/v1/transactions", new { kind = "Expense", accountId = acc, amountCents = 2500, occurredOn = "2026-12-03", description = "Cinema", categoryId = cat }, HttpStatusCode.Created);
        await api.PostAsync($"/api/v1/transactions/{tx.Id()}/reverse", new { reason = "lançado errado" });
        Assert.Equal(10000, await Balance(api, acc));
        var list = await api.GetAsync($"/api/v1/transactions?accountId={acc}");
        var original = list.GetProperty("items").EnumerateArray().Single(t => t.Id() == tx.Id());
        Assert.Equal("Reversed", original.GetProperty("status").GetString());
        await api.PostAsync($"/api/v1/transactions/{tx.Id()}/reverse", new { reason = "de novo" }, HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task ConcurrentRequestsWithSameKey_CreateOneTransaction()
    {
        var api = fx.NewUser();
        var acc = await CreateAccount(api, "Conta", 100000);
        var cat = await CategoryId(api, "Lazer");
        var body = new { kind = "Expense", accountId = acc, amountCents = 1000, occurredOn = "2026-12-03", description = "Bar", categoryId = cat };
        var key = Guid.NewGuid().ToString();
        var responses = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => api.RawPostAsync("/api/v1/transactions", body, key)));
        Assert.Contains(responses, r => r.StatusCode == HttpStatusCode.Created);
        Assert.All(responses, r => Assert.True(r.StatusCode is HttpStatusCode.Created or HttpStatusCode.Conflict, r.StatusCode.ToString()));
        Assert.Equal(99000, await Balance(api, acc));
        var list = await api.GetAsync($"/api/v1/transactions?accountId={acc}&kind=Expense");
        Assert.Equal(1, list.GetProperty("total").GetInt32());

        var replay = await api.RawPostAsync("/api/v1/transactions", body, key);
        Assert.Equal(HttpStatusCode.Created, replay.StatusCode);
        var differentPayload = await api.RawPostAsync("/api/v1/transactions", body with { amountCents = 2000 }, key);
        Assert.Equal(HttpStatusCode.Conflict, differentPayload.StatusCode);
    }

    [Fact]
    public async Task MissingIdempotencyKey_IsRejected()
    {
        var api = fx.NewUser();
        var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/transfers") { Content = new StringContent("{}", System.Text.Encoding.UTF8, "application/json") };
        var res = await api.Http.SendAsync(req);
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }

    [Fact]
    public async Task BenefitAccount_IsNotFreeCash()
    {
        var api = fx.NewUser();
        await CreateAccount(api, "Conta", 10000);
        await CreateAccount(api, "VR", 50000, "Benefit");
        var cash = await api.GetAsync("/api/v1/accounts/cash?asOf=2026-12-31");
        Assert.Equal(60000, cash.Cents("realCashCents"));
        Assert.Equal(10000, cash.Cents("freeCashCents"));
    }

    [Fact]
    public async Task Adjustment_SetsTargetBalance_WithoutIncomeOrExpense()
    {
        var api = fx.NewUser();
        var acc = await CreateAccount(api, "Carteira", 5000, "Wallet");
        await api.PostAsync("/api/v1/adjustments", new { accountId = acc, targetBalanceCents = 4200, date = "2026-12-05", reason = "contagem" }, HttpStatusCode.Created);
        Assert.Equal(4200, await Balance(api, acc));
        var report = await api.GetAsync("/api/v1/reports/income-expense?from=2026-12-01&to=2026-12-31");
        Assert.Equal(0, report.Cents("expenseCents"));
    }

    [Fact]
    public async Task Search_FindsByDescriptionAndAmount()
    {
        var api = fx.NewUser();
        var acc = await CreateAccount(api, "Conta", 100000);
        var cat = await CategoryId(api, "Lazer");
        await api.PostAsync("/api/v1/transactions", new { kind = "Expense", accountId = acc, amountCents = 4590, occurredOn = "2026-12-03", description = "Pizzaria Napoli", categoryId = cat }, HttpStatusCode.Created);
        Assert.Equal(1, (await api.GetAsync("/api/v1/transactions?search=napoli")).GetProperty("total").GetInt32());
        Assert.Equal(1, (await api.GetAsync("/api/v1/transactions?search=45,90")).GetProperty("total").GetInt32());
    }
}
