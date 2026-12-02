using System.Net;
using System.Text.Json;
using FinWell.Application.Abstractions;
using FinWell.Application.Schedules;
using FinWell.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static FinWell.IntegrationTests.AccountsAndTransactionsTests;
using static FinWell.IntegrationTests.CardsTests;

namespace FinWell.IntegrationTests;

[Collection("db")]
public class PlanningTests(PostgresFixture fx)
{
    private static async Task<Guid> Salary(ApiClient api, Guid account, long amount, int day, string start = "2026-12-01", bool estimate = false)
    {
        var cat = await CategoryId(api, "Salário");
        var s = await api.PostAsync("/api/v1/schedules", new
        {
            name = "Salário", kind = "Income", incomeType = "Salary", amountCents = amount, isEstimate = estimate, accountId = account, categoryId = cat,
            frequency = "Monthly", interval = 1, startDate = start, dayOfMonth = day, shift = "None", calendar = "Labor",
        }, HttpStatusCode.Created);
        return s.Id();
    }

    private static async Task<JsonElement[]> Occurrences(ApiClient api, string from, string to) =>
        (await api.GetAsync($"/api/v1/occurrences?from={from}&to={to}")).EnumerateArray().ToArray();

    [Fact]
    public async Task AC06_ExpectedSalary_IsNotRealCash_AndConfirmationReplacesForecast()
    {
        var api = fx.NewUser();
        var acc = await CreateAccount(api, "Conta");
        await Salary(api, acc, 300000, 5);

        var budget = await api.GetAsync("/api/v1/budgets/2026-12");
        Assert.Equal(0, budget.Cents("toAllocateRealCents"));
        Assert.Equal(300000, budget.Cents("expectedIncomeCents"));
        Assert.Equal(0, (await api.GetAsync("/api/v1/accounts/cash")).Cents("realCashCents"));

        var before = await api.GetAsync("/api/v1/forecast?from=2026-12-01&to=2026-12-31");
        Assert.Equal(300000, before.Cents("endBalanceCents"));

        var occurrence = (await Occurrences(api, "2026-12-01", "2026-12-31")).Single();
        await api.PostAsync($"/api/v1/occurrences/{occurrence.Id()}/confirm", new { postedOn = "2026-12-01" });

        Assert.Equal(300000, (await api.GetAsync("/api/v1/accounts/cash")).Cents("realCashCents"));
        var after = await api.GetAsync("/api/v1/forecast?from=2026-12-01&to=2026-12-31");
        Assert.Equal(300000, after.Cents("endBalanceCents"));
        budget = await api.GetAsync("/api/v1/budgets/2026-12");
        Assert.Equal(300000, budget.Cents("toAllocateRealCents"));
        Assert.Equal(0, budget.Cents("expectedIncomeCents"));
    }

    [Fact]
    public async Task AC09_ForecastIncludesAllCardDebt_WithoutDoubleCounting_AndFindsDeficitBeforeSalary()
    {
        var api = fx.NewUser();
        var acc = await CreateAccount(api, "Conta");
        await Salary(api, acc, 300000, 15, start: "2027-01-01");
        var card = await CreateCard(api, closing: 3, due: 10);
        await Purchase(api, card, 120000, 6);

        var forecast = await api.GetAsync("/api/v1/forecast?from=2026-12-01&to=2027-12-31");
        var events = forecast.GetProperty("days").EnumerateArray().SelectMany(d => d.GetProperty("events").EnumerateArray()).ToArray();
        Assert.Equal(6, events.Count(e => e.GetProperty("sourceType").GetString() == "statement"));
        Assert.DoesNotContain(events, e => e.GetProperty("sourceType").GetString() == "installment");
        Assert.Equal(-120000, events.Where(e => e.GetProperty("sourceType").GetString() == "statement").Sum(e => e.Cents("amountCents")));
        // First statement is due 2027-01-11 (the 10th is a Sunday); salary only arrives on 2027-01-15.
        Assert.Equal("2027-01-11", forecast.GetProperty("firstNegativeDate").GetString());
    }

    [Fact]
    public async Task ProjectedDeficit_RaisesSpecificAlert()
    {
        var api = fx.NewUser();
        await CreateAccount(api, "Conta", 10000);
        var card = await CreateCard(api, closing: 3, due: 10);
        await Purchase(api, card, 50000, 1, date: "2026-11-25");
        var alerts = (await api.GetAsync("/api/v1/alerts")).EnumerateArray().ToArray();
        var deficit = alerts.Single(a => a.GetProperty("code").GetString() == "ProjectedDeficit");
        Assert.Equal("Déficit projetado", deficit.GetProperty("message").GetString());
    }

    [Fact]
    public async Task OccurrenceGeneration_IsIdempotent()
    {
        var api = fx.NewUser();
        var acc = await CreateAccount(api, "Conta");
        await Salary(api, acc, 100000, 5);
        var first = (await Occurrences(api, "2026-01-01", "2028-12-31")).Length;

        var ws = await fx.InWorkspaceAsync(Guid.Empty, async sp =>
            await sp.GetRequiredService<IFinWellDb>().Workspaces.Where(w => w.OwnerEmail == api.Email).Select(w => w.Id).SingleAsync());
        for (var i = 0; i < 2; i++)
            await fx.InWorkspaceAsync(ws, sp => sp.GetRequiredService<OccurrenceService>().GenerateAsync(new DateOnly(2027, 11, 30)));
        Assert.Equal(first, (await Occurrences(api, "2026-01-01", "2028-12-31")).Length);
        Assert.Equal(12, first);
    }

    [Fact]
    public async Task ConfirmedOccurrence_IsNotRegenerated_AndSkippedDisappearsFromForecast()
    {
        var api = fx.NewUser();
        var acc = await CreateAccount(api, "Conta", 100000);
        var rent = await CategoryId(api, "Moradia");
        await api.PostAsync("/api/v1/schedules", new
        {
            name = "Aluguel", kind = "Expense", amountCents = 150000, accountId = acc, categoryId = rent,
            frequency = "Monthly", interval = 1, startDate = "2026-12-01", dayOfMonth = 10, shift = "Next", calendar = "Banking",
        }, HttpStatusCode.Created);
        var occs = await Occurrences(api, "2026-12-01", "2027-01-31");
        await api.PostAsync($"/api/v1/occurrences/{occs[0].Id()}/confirm", new { });
        await api.PostAsync($"/api/v1/occurrences/{occs[1].Id()}/skip", new { });

        var forecast = await api.GetAsync("/api/v1/forecast?from=2026-12-01&to=2027-01-31");
        Assert.Equal(-50000, forecast.Cents("endBalanceCents"));
        var after = await Occurrences(api, "2026-12-01", "2027-01-31");
        Assert.Equal(["Confirmed", "Skipped"], after.Select(o => o.GetProperty("status").GetString()));
    }

    [Fact]
    public async Task Loan_InstallmentsEnterForecast_AndPaymentReducesDebt()
    {
        var api = fx.NewUser();
        var acc = await CreateAccount(api, "Conta", 300000);
        var loan = await api.PostAsync("/api/v1/loans", new
        {
            name = "Carro", lender = "Banco Y", outstandingCents = 227100, startDate = "2026-11-01",
            installments = new[]
            {
                new { number = 1, dueDate = "2026-12-15", amountCents = 75700, principalCents = (long?)70000, interestCents = (long?)5700 },
                new { number = 2, dueDate = "2027-01-15", amountCents = 75700, principalCents = (long?)null, interestCents = (long?)null },
                new { number = 3, dueDate = "2027-02-15", amountCents = 75700, principalCents = (long?)null, interestCents = (long?)null },
            },
        }, HttpStatusCode.Created);
        var forecast = await api.GetAsync("/api/v1/forecast?from=2026-12-01&to=2027-03-31");
        Assert.Equal(300000 - 227100, forecast.Cents("endBalanceCents"));

        await api.PostAsync($"/api/v1/loans/{loan.Id()}/installments/1/pay", new { fromAccountId = acc, paidOn = "2026-12-15" }, HttpStatusCode.Created);
        var updated = await api.GetAsync($"/api/v1/loans/{loan.Id()}");
        Assert.Equal(157100, updated.Cents("outstandingCents"));
        var report = await api.GetAsync("/api/v1/reports/income-expense?from=2026-12-01&to=2026-12-31");
        Assert.Equal(5700, report.Cents("expenseCents"));
    }

    [Fact]
    public async Task GoalContribution_ReservesCash_WithoutChangingBankBalance()
    {
        var api = fx.NewUser();
        var acc = await CreateAccount(api, "Conta", 100000);
        var goal = await api.PostAsync("/api/v1/goals", new { name = "Reserva de emergência", kind = "Emergency", targetCents = 600000 }, HttpStatusCode.Created);
        await api.PostAsync($"/api/v1/goals/{goal.Id()}/contribute", new { amountCents = 25000 });
        var dto = (await api.GetAsync("/api/v1/goals")).EnumerateArray().Single();
        Assert.Equal(25000, dto.Cents("reservedCents"));
        Assert.Equal(100000, (await api.GetAsync($"/api/v1/accounts/{acc}/balance")).Cents("balanceCents"));
        Assert.Equal(75000, (await api.GetAsync("/api/v1/reservations/free-cash")).Cents("freeCashAfterReservationsCents"));
    }

    [Fact]
    public async Task ForecastStartingInTheFuture_CarriesEventsBetweenTodayAndStart()
    {
        var api = fx.NewUser();
        var acc = await CreateAccount(api, "Conta", 100000);
        var rent = await CategoryId(api, "Moradia");
        await api.PostAsync("/api/v1/schedules", new
        {
            name = "Aluguel", kind = "Expense", amountCents = 30000, accountId = acc, categoryId = rent,
            frequency = "Monthly", interval = 1, startDate = "2026-12-01", dayOfMonth = 10, shift = "None", calendar = "Banking",
        }, HttpStatusCode.Created);
        var january = await api.GetAsync("/api/v1/forecast?from=2027-01-01&to=2027-01-31");
        Assert.Equal("2027-01-01", january.GetProperty("from").GetString());
        Assert.Equal(70000, january.Cents("startBalanceCents"));
        Assert.Equal(40000, january.Cents("endBalanceCents"));
        Assert.Equal(31, january.GetProperty("days").GetArrayLength());
    }

    [Fact]
    public async Task ScenarioPreview_DoesNotChangeRealData()
    {
        var api = fx.NewUser();
        await CreateAccount(api, "Conta", 100000);
        var preview = await api.PostAsync("/api/v1/scenarios/preview", new
        {
            from = "2026-12-01", to = "2026-12-31",
            addEvents = new[] { new { date = "2026-12-20", amountCents = -150000L, description = "Viagem" } },
        });
        Assert.Equal(-50000, preview.GetProperty("scenario").Cents("endBalanceCents"));
        Assert.Equal(100000, preview.GetProperty("baseline").Cents("endBalanceCents"));
        Assert.Equal(100000, (await api.GetAsync("/api/v1/accounts/cash")).Cents("realCashCents"));
    }

    [Fact]
    public async Task Dashboard_SummarizesPositionsSeparately()
    {
        var api = fx.NewUser();
        await CreateAccount(api, "Conta", 100000);
        await CreateAccount(api, "VR", 30000, "Benefit");
        var card = await CreateCard(api);
        await Purchase(api, card, 60000, 3);
        var dash = await api.GetAsync("/api/v1/dashboard");
        Assert.Equal(130000, dash.Cents("realCashCents"));
        Assert.Equal(100000, dash.Cents("freeCashCents"));
        Assert.Equal(60000, dash.Cents("cardDebtCents"));
        Assert.Equal(70000, dash.Cents("trackedNetWorthCents"));
        Assert.Equal("limited", dash.GetProperty("netWorthCoverage").GetString());
        Assert.True(dash.GetProperty("series").GetArrayLength() >= 90);
    }
}
