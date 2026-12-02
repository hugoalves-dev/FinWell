using System.Text.Json;
using FinWell.IntegrationTests.Infrastructure;
using static FinWell.IntegrationTests.AccountsAndTransactionsTests;
using static FinWell.IntegrationTests.CardsTests;

namespace FinWell.IntegrationTests;

/// <summary>
/// Issuers round installments their own way (Nubank: R$ 407,16 in 3x = 135,74 + 135,71 + 135,71), which an even split
/// cannot reproduce. Each bill in FinWell must show exactly what the issuer billed, without counting the debt twice.
/// </summary>
[Collection("db")]
public class InstallmentCentsTests(PostgresFixture fx)
{
    private static async Task ImportBill(ApiClient api, Guid account, string month, string line)
    {
        var preview = await api.PostAsync("/api/v1/imports/preview", new { accountId = account, csvText = $"date,title,amount\n{line}\n", preset = "nubank-card", statementMonth = month });
        await api.PostAsync($"/api/v1/imports/{preview.Id()}/confirm", new { });
    }

    private static async Task<JsonElement> ApproveAllAsCreate(ApiClient api, Guid category)
    {
        var records = (await api.GetAsync("/api/v1/reconciliation")).GetProperty("items").EnumerateArray().ToArray();
        return await api.PostAsync("/api/v1/reconciliation/approve",
            new { items = records.Select(r => new { recordId = r.Id(), action = "Create", categoryId = category }).ToArray() });
    }

    private static async Task<Dictionary<string, long>> Bills(ApiClient api, Guid card) =>
        (await api.GetAsync($"/api/v1/cards/{card}/statements")).EnumerateArray()
            .ToDictionary(s => s.GetProperty("month").GetString()!, s => s.Cents("totalCents"));

    private async Task<(ApiClient Api, Guid Card, Guid Account, Guid Category)> Setup()
    {
        var api = fx.NewUser();
        var card = await CreateCard(api);
        var account = (await api.GetAsync($"/api/v1/cards/{card}")).GetProperty("accountId").GetGuid();
        return (api, card, account, await CategoryId(api, "Compras"));
    }

    [Fact]
    public async Task BillsAlreadyImported_DefineEachInstallment_WhenThePurchaseIsCreated()
    {
        var (api, card, account, cat) = await Setup();
        await ImportBill(api, account, "2026-12", "2026-11-20,RV Company Auto Center - Parcela 1/3,135.74");
        await ImportBill(api, account, "2027-01", "2026-11-20,RV Company Auto Center - Parcela 2/3,135.71");
        await ImportBill(api, account, "2027-02", "2026-11-20,RV Company Auto Center - Parcela 3/3,135.71");

        var result = await ApproveAllAsCreate(api, cat);

        Assert.Equal(1, result.GetProperty("created").GetInt32());
        Assert.Equal(2, result.GetProperty("linked").GetInt32());
        Assert.Equal(40716, (await api.GetAsync($"/api/v1/cards/{card}")).Cents("debtCents"));
        var bills = await Bills(api, card);
        Assert.Equal(13574, bills["2026-12"]);
        Assert.Equal(13571, bills["2027-01"]);
        Assert.Equal(13571, bills["2027-02"]);
    }

    [Fact]
    public async Task LaterBillOffByCents_LinksToTheInstallment_AndEachBillMatchesTheIssuer()
    {
        var (api, card, account, cat) = await Setup();
        // Only the first bill is known when the purchase is created: later installments are estimated.
        await ImportBill(api, account, "2026-12", "2026-11-20,RV Company Auto Center - Parcela 1/3,135.74");
        await ApproveAllAsCreate(api, cat);

        await ImportBill(api, account, "2027-01", "2026-11-20,RV Company Auto Center - Parcela 2/3,135.71");
        Assert.Equal(1, (await ApproveAllAsCreate(api, cat)).GetProperty("linked").GetInt32());
        await ImportBill(api, account, "2027-02", "2026-11-20,RV Company Auto Center - Parcela 3/3,135.71");
        Assert.Equal(1, (await ApproveAllAsCreate(api, cat)).GetProperty("linked").GetInt32());

        var bills = await Bills(api, card);
        Assert.Equal(13574, bills["2026-12"]);
        Assert.Equal(13571, bills["2027-01"]);
        Assert.Equal(13571, bills["2027-02"]);
        Assert.Equal(40716, (await api.GetAsync($"/api/v1/cards/{card}")).Cents("debtCents"));
    }

    [Fact]
    public async Task ADifferentAmount_IsNotTreatedAsTheSameInstallment()
    {
        var (api, card, account, cat) = await Setup();
        await ImportBill(api, account, "2026-12", "2026-11-20,Loja - Parcela 1/2,100.00");
        await ApproveAllAsCreate(api, cat);
        await ImportBill(api, account, "2027-01", "2026-11-20,Loja - Parcela 2/2,180.00");
        var result = await ApproveAllAsCreate(api, cat);
        Assert.Equal(1, result.GetProperty("created").GetInt32());
    }
}
