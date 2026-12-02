using System.Net;
using System.Text.Json;
using FinWell.IntegrationTests.Infrastructure;
using static FinWell.IntegrationTests.AccountsAndTransactionsTests;

namespace FinWell.IntegrationTests;

[Collection("db")]
public class CardsTests(PostgresFixture fx)
{
    internal static async Task<Guid> CreateCard(ApiClient api, int closing = 3, int due = 10, long limit = 500000)
    {
        var card = await api.PostAsync("/api/v1/cards", new { name = "Roxinho", issuer = "Banco X", lastDigits = "1234", limitCents = limit, closingDay = closing, dueDay = due }, HttpStatusCode.Created);
        return card.Id();
    }

    internal static async Task<JsonElement> Purchase(ApiClient api, Guid card, long total, int count, string date = "2026-12-05", string? firstStatementMonth = null, bool planned = false)
    {
        var cat = await CategoryId(api, "Compras");
        return await api.PostAsync($"/api/v1/cards/{card}/purchases", new
        {
            purchasedOn = date, totalCents = total, installmentCount = count, description = "Notebook", merchant = "Loja",
            categoryId = cat, firstStatementMonth, planned,
        }, HttpStatusCode.Created);
    }

    private static async Task<JsonElement> Overview(ApiClient api, Guid card) => await api.GetAsync($"/api/v1/cards/{card}");

    private static async Task<JsonElement[]> Statements(ApiClient api, Guid card) =>
        (await api.GetAsync($"/api/v1/cards/{card}/statements")).EnumerateArray().ToArray();

    private static JsonElement StatementFor(JsonElement[] list, string month) =>
        list.Single(s => s.GetProperty("month").GetString() == month);

    [Fact]
    public async Task AC01_InstallmentPurchase_RecognizesFullDebt_WithoutTouchingCash()
    {
        var api = fx.NewUser();
        var checking = await CreateAccount(api, "Conta", 300000);
        var card = await CreateCard(api);

        var purchase = await Purchase(api, card, 120000, 6);
        Assert.Equal("2027-01", purchase.GetProperty("firstStatementMonth").GetString());

        var overview = await Overview(api, card);
        Assert.Equal(120000, overview.Cents("debtCents"));
        Assert.Equal(380000, overview.Cents("availableLimitEstimatedCents"));

        var statements = await Statements(api, card);
        foreach (var m in new[] { "2027-01", "2027-02", "2027-03", "2027-04", "2027-05", "2027-06" })
            Assert.Equal(20000, StatementFor(statements, m).Cents("totalCents"));
        Assert.Equal(6, statements.Length);

        var balance = await api.GetAsync($"/api/v1/accounts/{checking}/balance?asOf=2027-12-31");
        Assert.Equal(300000, balance.Cents("balanceCents"));
    }

    [Fact]
    public async Task AC02_UnevenInstallments_SumExactly()
    {
        var api = fx.NewUser();
        var card = await CreateCard(api);
        var purchase = await Purchase(api, card, 10000, 3);
        var amounts = purchase.GetProperty("installments").EnumerateArray().Select(i => i.Cents("amountCents")).ToArray();
        Assert.Equal(new long[] { 3334, 3333, 3333 }, amounts);
    }

    [Fact]
    public async Task AC03_PaymentReducesCashAndDebt_WithoutNewExpense_PartialKeepsRemainder()
    {
        var api = fx.NewUser();
        var checking = await CreateAccount(api, "Conta", 300000);
        var card = await CreateCard(api);
        await Purchase(api, card, 120000, 6);
        var statements = await Statements(api, card);
        var jan = StatementFor(statements, "2027-01").Id();
        var feb = StatementFor(statements, "2027-02").Id();

        var expenseBefore = (await api.GetAsync("/api/v1/reports/income-expense?from=2026-01-01&to=2027-12-31")).Cents("expenseCents");
        await api.PostAsync($"/api/v1/statements/{jan}/payments", new { fromAccountId = checking, amountCents = 20000, paidOn = "2027-01-10" }, HttpStatusCode.Created);

        Assert.Equal(280000, (await api.GetAsync($"/api/v1/accounts/{checking}/balance?asOf=2027-12-31")).Cents("balanceCents"));
        Assert.Equal(100000, (await Overview(api, card)).Cents("debtCents"));
        var expenseAfter = (await api.GetAsync("/api/v1/reports/income-expense?from=2026-01-01&to=2027-12-31")).Cents("expenseCents");
        Assert.Equal(expenseBefore, expenseAfter);
        var janDetail = await api.GetAsync($"/api/v1/statements/{jan}");
        Assert.Equal("Paid", janDetail.GetProperty("settlement").GetString());

        await api.PostAsync($"/api/v1/statements/{feb}/payments", new { fromAccountId = checking, amountCents = 5000, paidOn = "2027-01-15" }, HttpStatusCode.Created);
        var febDetail = await api.GetAsync($"/api/v1/statements/{feb}");
        Assert.Equal(15000, febDetail.Cents("openCents"));
        Assert.Equal("PartiallyPaid", febDetail.GetProperty("settlement").GetString());
    }

    [Fact]
    public async Task AC04_PlannedPurchase_DoesNotAffectDebt_ConfirmDoesNotDuplicate()
    {
        var api = fx.NewUser();
        var card = await CreateCard(api);
        var planned = await Purchase(api, card, 120000, 6, planned: true);
        Assert.Equal("Planned", planned.GetProperty("status").GetString());
        Assert.Equal(0, (await Overview(api, card)).Cents("debtCents"));
        Assert.Empty(await Statements(api, card));

        await api.PostAsync($"/api/v1/purchases/{planned.Id()}/confirm", new { });
        Assert.Equal(120000, (await Overview(api, card)).Cents("debtCents"));
        var statements = await Statements(api, card);
        Assert.Equal(6, statements.Length);
        Assert.All(statements, s => Assert.Equal(20000, s.Cents("totalCents")));
        await api.PostAsync($"/api/v1/purchases/{planned.Id()}/confirm", new { }, HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task AC05_PurchaseOnClosingDay_GoesToNextStatement_AndUserCanOverride()
    {
        var api = fx.NewUser();
        var card = await CreateCard(api, closing: 3, due: 10);
        var onClosing = await Purchase(api, card, 5000, 1, date: "2026-12-03");
        Assert.Equal("2027-01", onClosing.GetProperty("firstStatementMonth").GetString());
        var overridden = await Purchase(api, card, 5000, 1, date: "2026-12-03", firstStatementMonth: "2026-12");
        Assert.Equal("2026-12", overridden.GetProperty("firstStatementMonth").GetString());

        var shortMonth = await CreateCard(api, closing: 31, due: 10);
        var p = await Purchase(api, shortMonth, 5000, 1, date: "2027-02-28");
        Assert.Equal("2027-04", p.GetProperty("firstStatementMonth").GetString());
        var march = StatementFor(await Statements(api, shortMonth), "2027-04");
        Assert.Equal("2027-03-31", march.GetProperty("closingDate").GetString());
    }

    [Fact]
    public async Task Overpayment_LeavesCreditOnStatement()
    {
        var api = fx.NewUser();
        var checking = await CreateAccount(api, "Conta", 100000);
        var card = await CreateCard(api);
        await Purchase(api, card, 10000, 1);
        var st = (await Statements(api, card)).Single().Id();
        await api.PostAsync($"/api/v1/statements/{st}/payments", new { fromAccountId = checking, amountCents = 12000, paidOn = "2027-01-05" }, HttpStatusCode.Created);
        var detail = await api.GetAsync($"/api/v1/statements/{st}");
        Assert.Equal("Credit", detail.GetProperty("settlement").GetString());
        Assert.Equal(-2000, detail.Cents("openCents"));
        Assert.Equal(-2000, (await Overview(api, card)).Cents("debtCents"));
    }

    [Fact]
    public async Task Preview_ShowsEachStatementBeforeConfirming()
    {
        var api = fx.NewUser();
        var card = await CreateCard(api);
        var cat = await CategoryId(api, "Compras");
        var preview = await api.PostAsync($"/api/v1/cards/{card}/purchases/preview", new
        {
            purchasedOn = "2026-12-05", totalCents = 120000, installmentCount = 6, description = "TV", categoryId = cat,
        });
        var items = preview.GetProperty("installments").EnumerateArray().ToArray();
        Assert.Equal(6, items.Length);
        // 2027-01-10 is a Sunday: due date shifts to the next business day.
        Assert.Equal("2027-01-11", items[0].GetProperty("dueDate").GetString());
        Assert.Equal(0, preview.Cents("debtBeforeCents"));
        Assert.Equal(120000, preview.Cents("debtAfterCents"));
        Assert.Equal(0, preview.Cents("cashImpactCents"));
        Assert.Equal(0, (await Overview(api, card)).Cents("debtCents"));
    }

    [Fact]
    public async Task Cancel_OpenPurchase_RemovesInstallmentsAndDebt()
    {
        var api = fx.NewUser();
        var card = await CreateCard(api);
        var purchase = await Purchase(api, card, 30000, 3);
        await api.PostAsync($"/api/v1/purchases/{purchase.Id()}/cancel", new { reason = "devolvido", date = "2026-12-06" });
        Assert.Equal(0, (await Overview(api, card)).Cents("debtCents"));
        Assert.All(await Statements(api, card), s => Assert.Equal(0, s.Cents("totalCents")));
    }

    [Fact]
    public async Task Fee_Adjustment_IncreasesStatementAndDebt()
    {
        var api = fx.NewUser();
        var card = await CreateCard(api);
        await Purchase(api, card, 10000, 1);
        var st = (await Statements(api, card)).Single().Id();
        await api.PostAsync($"/api/v1/statements/{st}/adjustments", new { kind = "Interest", amountCents = 1500, description = "Juros rotativo", on = "2027-01-03" }, HttpStatusCode.Created);
        Assert.Equal(11500, (await api.GetAsync($"/api/v1/statements/{st}")).Cents("totalCents"));
        Assert.Equal(11500, (await Overview(api, card)).Cents("debtCents"));
    }
}
