using FinWell.IntegrationTests.Infrastructure;
using static FinWell.IntegrationTests.AccountsAndTransactionsTests;

namespace FinWell.IntegrationTests;

/// <summary>Imported Pix between own accounts and investment moves (RDB) become transfers: no income or expense.</summary>
[Collection("db")]
public class ReviewTransferTests(PostgresFixture fx)
{
    private static string Ofx(string fitId, string date, string amount, string memo) =>
        $"OFXHEADER:100\n<OFX><BANKMSGSRSV1><STMTTRNRS><STMTRS><BANKTRANLIST>\n<STMTTRN><TRNTYPE>XFER<DTPOSTED>{date}<TRNAMT>{amount}<FITID>{fitId}<MEMO>{memo}</STMTTRN>\n</BANKTRANLIST></STMTRS></STMTTRNRS></BANKMSGSRSV1></OFX>";

    private static async Task<string> ImportOne(ApiClient api, Guid account, string ofx)
    {
        var preview = await api.PostAsync("/api/v1/imports/preview", new { accountId = account, content = ofx });
        await api.PostAsync($"/api/v1/imports/{preview.Id()}/confirm", new { });
        var items = (await api.GetAsync($"/api/v1/reconciliation?accountId={account}")).GetProperty("items").EnumerateArray().ToArray();
        return items.Single().GetProperty("id").GetString()!;
    }

    private static async Task<long> Balance(ApiClient api, Guid id) =>
        (await api.GetAsync($"/api/v1/accounts/{id}/balance?asOf=2026-12-31")).Cents("balanceCents");

    [Fact]
    public async Task Outflow_ToOwnAccount_BecomesATransfer_AndTheOtherSideLinksToIt()
    {
        var api = fx.NewUser();
        var checking = await CreateAccount(api, "Nubank", 100000);
        var savings = await CreateAccount(api, "Caixinha RDB", 0, "Savings");

        var outflow = await ImportOne(api, checking, Ofx("t-1", "20261202", "-500.00", "Aplicação RDB"));
        var result = await api.PostAsync("/api/v1/reconciliation/approve",
            new { items = new[] { new { recordId = outflow, action = "Create", transferAccountId = savings } } });
        Assert.Equal(1, result.GetProperty("created").GetInt32());
        Assert.Equal(50000, await Balance(api, checking));
        Assert.Equal(50000, await Balance(api, savings));
        var transfer = (await api.GetAsync($"/api/v1/transactions?accountId={checking}")).GetProperty("items").EnumerateArray()
            .Single(t => t.GetProperty("kind").GetString() == "Transfer");

        // The same move seen from the savings statement links to that transfer instead of creating another one.
        var inflow = await ImportOne(api, savings, Ofx("t-2", "20261202", "500.00", "Aplicação RDB"));
        var suggestion = (await api.GetAsync($"/api/v1/reconciliation?accountId={savings}")).GetProperty("items")[0]
            .GetProperty("suggestions").EnumerateArray().Single();
        Assert.Equal(transfer.GetProperty("id").GetGuid(), suggestion.GetProperty("targetId").GetGuid());
        await api.PostAsync("/api/v1/reconciliation/approve",
            new { items = new[] { new { recordId = inflow, action = "Link", targetType = "Transaction", targetId = suggestion.GetProperty("targetId").GetGuid() } } });
        Assert.Equal(50000, await Balance(api, savings));
    }

    [Fact]
    public async Task Inflow_FromOwnAccount_BecomesATransferInTheOtherDirection()
    {
        var api = fx.NewUser();
        var checking = await CreateAccount(api, "Nubank", 0);
        var other = await CreateAccount(api, "Inter", 80000);
        var inflow = await ImportOne(api, checking, Ofx("t-3", "20261203", "300.00", "Pix recebido - Vitor"));
        await api.PostAsync("/api/v1/reconciliation/approve",
            new { items = new[] { new { recordId = inflow, action = "Create", transferAccountId = other } } });
        Assert.Equal(30000, await Balance(api, checking));
        Assert.Equal(50000, await Balance(api, other));
    }
}
