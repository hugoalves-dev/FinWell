using System.Security.Cryptography;
using System.Text;
using FinWell.Infrastructure.Persistence;
using FinWell.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static FinWell.IntegrationTests.CardsTests;

namespace FinWell.IntegrationTests;

/// <summary>
/// Nubank card OFX: the FITID identifies the purchase, not the bill line. Every installment of a purchase carries the
/// same FITID in each monthly bill, and the same FITID can appear on more than one line of one bill.
/// </summary>
[Collection("db")]
public class NubankOfxIdentityTests(PostgresFixture fx)
{
    private static string Bill(params (string FitId, string Date, string Amount, string Memo)[] lines) =>
        "OFXHEADER:100\n<OFX><CREDITCARDMSGSRSV1><CCSTMTTRNRS><CCSTMTRS><BANKTRANLIST>\n" +
        string.Concat(lines.Select(l => $"<STMTTRN><TRNTYPE>DEBIT<DTPOSTED>{l.Date}<TRNAMT>{l.Amount}<FITID>{l.FitId}<MEMO>{l.Memo}</STMTTRN>\n")) +
        "</BANKTRANLIST></CCSTMTRS></CCSTMTTRNRS></CREDITCARDMSGSRSV1></OFX>";

    private static async Task<Guid> CardAccount(ApiClient api)
    {
        var card = await CreateCard(api);
        return (await api.GetAsync($"/api/v1/cards/{card}")).GetProperty("accountId").GetGuid();
    }

    private static async Task<int> Import(ApiClient api, Guid account, string month, string ofx)
    {
        var preview = await api.PostAsync("/api/v1/imports/preview", new { accountId = account, content = ofx, statementMonth = month });
        await api.PostAsync($"/api/v1/imports/{preview.Id()}/confirm", new { });
        return preview.GetProperty("newCount").GetInt32();
    }

    [Fact]
    public async Task InstallmentsOfOnePurchase_ShareTheFitId_AcrossBills_AndAreAllImported()
    {
        var api = fx.NewUser();
        var account = await CardAccount(api);
        Assert.Equal(1, await Import(api, account, "2027-01", Bill(("p-1", "20261207", "-100.00", "Loja - Parcela 1/3"))));
        Assert.Equal(1, await Import(api, account, "2027-02", Bill(("p-1", "20261207", "-100.00", "Loja - Parcela 2/3"))));
        Assert.Equal(1, await Import(api, account, "2027-03", Bill(("p-1", "20261207", "-100.00", "Loja - Parcela 3/3"))));

        // Re-importing any bill adds nothing.
        Assert.Equal(0, await Import(api, account, "2027-02", Bill(("p-1", "20261207", "-100.00", "Loja - Parcela 2/3"))));
        var pending = (await api.GetAsync("/api/v1/reconciliation")).GetProperty("pendingCount").GetInt32();
        Assert.Equal(3, pending);
    }

    [Fact]
    public async Task RepeatedFitIdWithinOneBill_ImportsEachLine_WithoutFailingTheBatch()
    {
        var api = fx.NewUser();
        var account = await CardAccount(api);
        var bill = Bill(("dup", "20261110", "-50.00", "Mercado"), ("dup", "20261110", "-1.90", "IOF de compra internacional"), ("other", "20261111", "-20.00", "Padaria"));
        Assert.Equal(3, await Import(api, account, "2026-12", bill));
        Assert.Equal(0, await Import(api, account, "2026-12", bill));
    }

    [Fact]
    public async Task RecordsImportedBeforeTheFix_AreStillRecognized_InTheirOwnBill()
    {
        var api = fx.NewUser();
        var account = await CardAccount(api);
        var january = Bill(("p-9", "20261207", "-100.00", "Loja - Parcela 1/2"));
        Assert.Equal(1, await Import(api, account, "2027-01", january));

        // Simulate the old identity (account + FITID) on the already imported record.
        await using (var scope = fx.Factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FinWellDbContext>();
            var legacy = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{account}|id|p-9")))[..32].ToLowerInvariant();
            var record = await db.ExternalRecords.IgnoreQueryFilters().SingleAsync(r => r.AccountId == account);
            record.ExternalId = legacy;
            await db.SaveChangesAsync();
        }

        Assert.Equal(0, await Import(api, account, "2027-01", january));
        Assert.Equal(1, await Import(api, account, "2027-02", Bill(("p-9", "20261207", "-100.00", "Loja - Parcela 2/2"))));
    }
}
