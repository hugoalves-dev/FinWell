using System.Net;
using System.Text.Json;
using FinWell.IntegrationTests.Infrastructure;
using static FinWell.IntegrationTests.AccountsAndTransactionsTests;
using static FinWell.IntegrationTests.CardsTests;

namespace FinWell.IntegrationTests;

[Collection("db")]
public class BudgetTests(PostgresFixture fx)
{
    private static async Task<Guid> EnvelopeCategory(ApiClient api, string name, bool moveToBill = false, bool rollover = false, string policy = "Envelope")
    {
        var cat = await api.PostAsync("/api/v1/categories", new { name, kind = "Expense", policy, moveToBillCoverage = moveToBill, rollover }, HttpStatusCode.Created);
        return cat.Id();
    }

    private static Task<JsonElement> Allocate(ApiClient api, Guid categoryId, long amount) =>
        api.PostAsync("/api/v1/reservations/allocate", new { kind = "Category", targetId = categoryId, amountCents = amount });

    private static async Task<long> Reserved(ApiClient api, string kind, Guid target)
    {
        var buckets = await api.GetAsync("/api/v1/reservations");
        return buckets.GetProperty("buckets").EnumerateArray()
            .Where(b => b.GetProperty("kind").GetString() == kind && b.GetProperty("targetId").GetGuid() == target)
            .Select(b => b.Cents("balanceCents")).SingleOrDefault();
    }

    [Fact]
    public async Task AC07_DistinctAlerts_AreReportedSeparately()
    {
        var api = fx.NewUser();
        var acc = await CreateAccount(api, "Conta", 1000);
        var envelope = await EnvelopeCategory(api, "Viagem");
        await Allocate(api, envelope, 5000);

        var food = await CategoryId(api, "Alimentação");
        await api.PutAsync($"/api/v1/budgets/2026-12/lines/{food}", new { plannedCents = 1000 });
        await api.PostAsync("/api/v1/transactions", new { kind = "Expense", accountId = acc, amountCents = 2000, occurredOn = "2026-12-01", description = "Jantar", categoryId = food }, HttpStatusCode.Created);

        var card = await CreateCard(api, closing: 3, due: 10);
        await Purchase(api, card, 3000, 1, date: "2026-11-25");

        var alerts = (await api.GetAsync("/api/v1/alerts")).EnumerateArray().ToArray();
        string Message(string code) => alerts.Single(a => a.GetProperty("code").GetString() == code).GetProperty("message").GetString()!;
        Assert.Equal("Reserva acima do caixa real", Message("ReservationAboveCash"));
        Assert.Equal("Categoria acima do limite", Message("CategoryOverLimit"));
        Assert.Equal("Fatura sem cobertura", Message("UncoveredStatement"));
        Assert.DoesNotContain(alerts, a => a.GetProperty("message").GetString() == "Overbudgeted");
    }

    [Fact]
    public async Task AC08_ReserveMovedToStatement_IsNotCountedTwice_AndPaymentConsumesIt()
    {
        var api = fx.NewUser();
        var acc = await CreateAccount(api, "Conta", 100000);
        var cat = await EnvelopeCategory(api, "Eletrônicos", moveToBill: true);
        await Allocate(api, cat, 30000);
        var card = await CreateCard(api);
        var purchase = await api.PostAsync($"/api/v1/cards/{card}/purchases", new
        {
            purchasedOn = "2026-12-05", totalCents = 20000, installmentCount = 1, description = "Fone", categoryId = cat,
        }, HttpStatusCode.Created);
        var statementId = purchase.GetProperty("installments")[0].GetProperty("statementId").GetGuid();

        Assert.Equal(10000, await Reserved(api, "Category", cat));
        Assert.Equal(20000, await Reserved(api, "Statement", statementId));
        var free = await api.GetAsync("/api/v1/reservations/free-cash?asOf=2027-12-31");
        Assert.Equal(30000, free.Cents("reservedCents"));
        Assert.Equal(70000, free.Cents("freeCashAfterReservationsCents"));
        Assert.Equal(20000, (await api.GetAsync($"/api/v1/statements/{statementId}")).Cents("coverageCents"));

        await api.PostAsync($"/api/v1/statements/{statementId}/payments", new { fromAccountId = acc, amountCents = 20000, paidOn = "2027-01-10" }, HttpStatusCode.Created);
        Assert.Equal(0, await Reserved(api, "Statement", statementId));
        free = await api.GetAsync("/api/v1/reservations/free-cash?asOf=2027-12-31");
        Assert.Equal(10000, free.Cents("reservedCents"));
        Assert.Equal(70000, free.Cents("freeCashAfterReservationsCents"));
    }

    [Fact]
    public async Task EnvelopeCashExpense_ConsumesReservation()
    {
        var api = fx.NewUser();
        var acc = await CreateAccount(api, "Conta", 50000);
        var cat = await EnvelopeCategory(api, "Presentes");
        await Allocate(api, cat, 10000);
        await api.PostAsync("/api/v1/transactions", new { kind = "Expense", accountId = acc, amountCents = 4000, occurredOn = "2026-12-02", description = "Presente", categoryId = cat }, HttpStatusCode.Created);
        Assert.Equal(6000, await Reserved(api, "Category", cat));
        var budget = await api.GetAsync("/api/v1/budgets/2026-12");
        var line = budget.GetProperty("lines").EnumerateArray().Single(l => l.GetProperty("categoryId").GetGuid() == cat);
        Assert.Equal(4000, line.Cents("spentCents"));
        Assert.Equal(6000, line.Cents("reservedCents"));
    }

    [Fact]
    public async Task Rollover_CarriesPositive_ButNotDeficitByDefault()
    {
        var api = fx.NewUser();
        var acc = await CreateAccount(api, "Conta", 100000);
        var fun = await EnvelopeCategory(api, "Hobbies", rollover: true, policy: "MonthlyCap");
        var bar = await EnvelopeCategory(api, "Bares", rollover: true, policy: "MonthlyCap");
        await api.PutAsync($"/api/v1/budgets/2026-11/lines/{fun}", new { plannedCents = 10000 });
        await api.PutAsync($"/api/v1/budgets/2026-11/lines/{bar}", new { plannedCents = 10000 });
        await api.PutAsync($"/api/v1/budgets/2026-12/lines/{fun}", new { plannedCents = 10000 });
        await api.PutAsync($"/api/v1/budgets/2026-12/lines/{bar}", new { plannedCents = 10000 });
        await api.PostAsync("/api/v1/transactions", new { kind = "Expense", accountId = acc, amountCents = 6000, occurredOn = "2026-11-10", description = "Lego", categoryId = fun }, HttpStatusCode.Created);
        await api.PostAsync("/api/v1/transactions", new { kind = "Expense", accountId = acc, amountCents = 15000, occurredOn = "2026-11-10", description = "Happy hour", categoryId = bar }, HttpStatusCode.Created);

        var dec = await api.GetAsync("/api/v1/budgets/2026-12");
        JsonElement Line(Guid id) => dec.GetProperty("lines").EnumerateArray().Single(l => l.GetProperty("categoryId").GetGuid() == id);
        Assert.Equal(4000, Line(fun).Cents("rolloverInCents"));
        Assert.Equal(14000, Line(fun).Cents("availableCents"));
        Assert.Equal(0, Line(bar).Cents("rolloverInCents"));
    }

    [Fact]
    public async Task InstallmentCompetence_SpreadsSpendingAcrossStatementMonths()
    {
        var api = fx.NewUser();
        var card = await CreateCard(api);
        var cat = await CategoryId(api, "Compras");
        await api.PostAsync($"/api/v1/cards/{card}/purchases", new
        {
            purchasedOn = "2026-12-05", totalCents = 30000, installmentCount = 3, description = "Cadeira", categoryId = cat, budgetCompetence = "Installment",
        }, HttpStatusCode.Created);
        async Task<long> Spent(string month) => (await api.GetAsync($"/api/v1/budgets/{month}")).GetProperty("lines").EnumerateArray()
            .Single(l => l.GetProperty("categoryId").GetGuid() == cat).Cents("spentCents");
        Assert.Equal(0, await Spent("2026-12"));
        Assert.Equal(10000, await Spent("2027-01"));
        Assert.Equal(10000, await Spent("2027-03"));
    }

    [Fact]
    public async Task CopyPreviousMonth_CopiesPlannedLines()
    {
        var api = fx.NewUser();
        var food = await CategoryId(api, "Alimentação");
        await api.PutAsync($"/api/v1/budgets/2026-12/lines/{food}", new { plannedCents = 80000 });
        await api.PostAsync("/api/v1/budgets/2027-01/copy-previous", new { });
        var jan = await api.GetAsync("/api/v1/budgets/2027-01");
        Assert.Equal(80000, jan.GetProperty("lines").EnumerateArray().Single(l => l.GetProperty("categoryId").GetGuid() == food).Cents("plannedCents"));
    }

    [Fact]
    public async Task MoveAndRelease_RespectBucketBalance()
    {
        var api = fx.NewUser();
        await CreateAccount(api, "Conta", 50000);
        var a = await EnvelopeCategory(api, "A");
        var b = await EnvelopeCategory(api, "B");
        await Allocate(api, a, 10000);
        await api.PostAsync("/api/v1/reservations/move", new { from = new { kind = "Category", targetId = a }, to = new { kind = "Category", targetId = b }, amountCents = 4000 });
        Assert.Equal(6000, await Reserved(api, "Category", a));
        Assert.Equal(4000, await Reserved(api, "Category", b));
        await api.PostAsync("/api/v1/reservations/release", new { kind = "Category", targetId = b, amountCents = 5000 }, HttpStatusCode.UnprocessableEntity);
    }
}
