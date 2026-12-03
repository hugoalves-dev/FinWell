using System.Net;
using FinWell.IntegrationTests.Infrastructure;
using static FinWell.IntegrationTests.AccountsAndTransactionsTests;

namespace FinWell.IntegrationTests;

/// <summary>A financing entered by mistake can be deleted while no installment was paid.</summary>
[Collection("db")]
public class LoanDeletionTests(PostgresFixture fx)
{
    private static async Task<Guid> CreateLoan(ApiClient api, long? outstanding = null) =>
        (await api.PostAsync("/api/v1/loans", new
        {
            name = "Carro",
            startDate = "2026-12-01",
            lender = "Itaú",
            outstandingCents = outstanding,
            installments = new[]
            {
                new { number = 1, dueDate = "2027-01-01", amountCents = 75590 },
                new { number = 2, dueDate = "2027-02-01", amountCents = 75590 },
            },
        }, HttpStatusCode.Created)).Id();

    [Fact]
    public async Task UnpaidLoan_IsDeleted_WithItsAccountAndOpeningDebt()
    {
        var api = fx.NewUser();
        var cash = await CreateAccount(api, "Conta", 100000);
        var netWorthBefore = (await api.GetAsync("/api/v1/dashboard")).Cents("trackedNetWorthCents");
        var loan = await CreateLoan(api, outstanding: 3_000_000);
        var loanAccount = (await api.GetAsync("/api/v1/accounts")).EnumerateArray().Single(a => a.GetProperty("kind").GetString() == "Loan").Id();

        await api.DeleteAsync($"/api/v1/loans/{loan}");

        Assert.Empty((await api.GetAsync("/api/v1/loans")).EnumerateArray());
        Assert.DoesNotContain(loanAccount, (await api.GetAsync("/api/v1/accounts")).EnumerateArray().Select(a => a.Id()));
        Assert.Equal(netWorthBefore, (await api.GetAsync("/api/v1/dashboard")).Cents("trackedNetWorthCents"));
        Assert.Equal(0, (await api.GetAsync("/api/v1/dashboard")).Cents("loanDebtCents"));
        Assert.Contains(cash, (await api.GetAsync("/api/v1/accounts")).EnumerateArray().Select(a => a.Id()));
        await api.DeleteAsync($"/api/v1/loans/{loan}", HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task LoanWithAPaidInstallment_CannotBeDeleted()
    {
        var api = fx.NewUser();
        var cash = await CreateAccount(api, "Conta", 500000);
        var loan = await CreateLoan(api);
        await api.PostAsync($"/api/v1/loans/{loan}/installments/1/pay", new { fromAccountId = cash, paidOn = "2026-12-01" }, HttpStatusCode.Created);

        var problem = await api.DeleteAsync($"/api/v1/loans/{loan}", HttpStatusCode.Conflict);
        Assert.Contains("paga", problem.GetProperty("detail").GetString());
        Assert.Single((await api.GetAsync("/api/v1/loans")).EnumerateArray());
    }
}
