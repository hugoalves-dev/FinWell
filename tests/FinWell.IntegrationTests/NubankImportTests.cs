using System.Net;
using System.Text.Json;
using FinWell.IntegrationTests.Infrastructure;
using static FinWell.IntegrationTests.AccountsAndTransactionsTests;
using static FinWell.IntegrationTests.CardsTests;

namespace FinWell.IntegrationTests;

/// <summary>Nubank exports: account statement (Data,Valor,Identificador,Descrição) and card bill (date,title,amount).</summary>
[Collection("db")]
public class NubankImportTests(PostgresFixture fx)
{
    private static async Task<JsonElement> ImportFile(ApiClient api, Guid account, string csv, string preset, string? statementMonth = null)
    {
        var preview = await api.PostAsync("/api/v1/imports/preview", new { accountId = account, csvText = csv, preset, statementMonth });
        return await api.PostAsync($"/api/v1/imports/{preview.Id()}/confirm", new { });
    }

    private static async Task<JsonElement[]> Pending(ApiClient api) =>
        (await api.GetAsync("/api/v1/reconciliation")).GetProperty("items").EnumerateArray().ToArray();

    private static async Task<Guid> CardAccount(ApiClient api, Guid card) => (await api.GetAsync($"/api/v1/cards/{card}")).GetProperty("accountId").GetGuid();

    [Fact]
    public async Task AccountStatement_UsesNubankIdentifier_ForDeduplication()
    {
        var api = fx.NewUser();
        var acc = await CreateAccount(api, "Nubank Conta", 100000);
        const string csv = """
            Data,Valor,Identificador,Descrição
            01/12/2026,-12.50,6a1b0000-0000-0000-0000-000000000001,Padaria
            01/12/2026,-12.50,6a1b0000-0000-0000-0000-000000000002,Padaria
            02/12/2026,3000.00,6a1b0000-0000-0000-0000-000000000003,Transferência recebida
            """;
        Assert.Equal(3, (await ImportFile(api, acc, csv, "nubank")).GetProperty("newCount").GetInt32());
        Assert.Equal(0, (await ImportFile(api, acc, csv, "nubank")).GetProperty("newCount").GetInt32());
        var amounts = (await Pending(api)).Select(p => p.Cents("amountCents")).Order().ToArray();
        Assert.Equal(new long[] { -1250, -1250, 300000 }, amounts);
    }

    [Fact]
    public async Task CardBill_InvertsSign_AndDetectsInstallments()
    {
        var api = fx.NewUser();
        var card = await CreateCard(api);
        var acc = await CardAccount(api, card);
        const string csv = """
            date,title,amount
            2026-12-05,Mercado,45.90
            2026-12-07,Loja Eletro - Parcela 1/3,100.00
            2026-12-08,Pagamento recebido,-500.00
            """;
        await ImportFile(api, acc, csv, "nubank-card", "2027-01");
        var items = await Pending(api);
        Assert.Equal(-4590, items.Single(i => i.GetProperty("description").GetString() == "Mercado").Cents("amountCents"));
        var parcel = items.Single(i => i.GetProperty("description").GetString()!.Contains("Parcela"));
        Assert.Equal(-10000, parcel.Cents("amountCents"));
        Assert.Equal(1, parcel.GetProperty("installmentNumber").GetInt32());
        Assert.Equal(3, parcel.GetProperty("installmentCount").GetInt32());
        Assert.Equal(50000, items.Single(i => i.GetProperty("description").GetString() == "Pagamento recebido").Cents("amountCents"));
    }

    [Fact]
    public async Task FirstInstallment_CreatesWholePurchase_LaterBillsLinkWithoutDuplicatingDebt()
    {
        var api = fx.NewUser();
        var card = await CreateCard(api);
        var acc = await CardAccount(api, card);
        var cat = await CategoryId(api, "Compras");
        await ImportFile(api, acc, "date,title,amount\n2026-12-07,Loja Eletro - Parcela 1/3,100.00\n", "nubank-card", "2027-01");
        var first = (await Pending(api)).Single();
        await api.PostAsync("/api/v1/reconciliation/approve", new { items = new[] { new { recordId = first.Id(), action = "Create", categoryId = cat } } });

        Assert.Equal(30000, (await api.GetAsync($"/api/v1/cards/{card}")).Cents("debtCents"));
        var statements = (await api.GetAsync($"/api/v1/cards/{card}/statements")).EnumerateArray().ToArray();
        Assert.Equal(["2027-01", "2027-02", "2027-03"], statements.Select(s => s.GetProperty("month").GetString()));

        await ImportFile(api, acc, "date,title,amount\n2026-12-07,Loja Eletro - Parcela 2/3,100.00\n", "nubank-card", "2027-02");
        var second = (await Pending(api)).Single();
        var suggestion = second.GetProperty("suggestions").EnumerateArray().First();
        Assert.Equal("Installment", suggestion.GetProperty("type").GetString());
        await api.PostAsync("/api/v1/reconciliation/approve", new
        {
            items = new[] { new { recordId = second.Id(), action = "Link", targetType = "Installment", targetId = suggestion.GetProperty("targetId").GetGuid() } },
        });
        Assert.Equal(30000, (await api.GetAsync($"/api/v1/cards/{card}")).Cents("debtCents"));
    }

    [Fact]
    public async Task CreateOnAnInstallmentThatAlreadyExists_LinksToIt_InsteadOfAddingDebt()
    {
        var api = fx.NewUser();
        var card = await CreateCard(api);
        var acc = await CardAccount(api, card);
        var cat = await CategoryId(api, "Compras");
        // Both bills are imported first; then every row is approved as Create in one batch (what an assistant tends to do).
        await ImportFile(api, acc, "date,title,amount\n2026-11-07,Notebook - Parcela 2/4,250.00\n", "nubank-card", "2027-01");
        await ImportFile(api, acc, "date,title,amount\n2026-11-07,Notebook - Parcela 3/4,250.00\n", "nubank-card", "2027-02");
        var records = (await Pending(api)).OrderBy(r => r.GetProperty("description").GetString()).ToArray();
        var result = await api.PostAsync("/api/v1/reconciliation/approve",
            new { items = records.Select(r => new { recordId = r.Id(), action = "Create", categoryId = cat }).ToArray() });

        // 2/4 creates installments 2..4 (R$ 750); 3/4 is the installment that already exists, so it is linked.
        Assert.Equal(75000, (await api.GetAsync($"/api/v1/cards/{card}")).Cents("debtCents"));
        Assert.Equal(1, result.GetProperty("created").GetInt32());
        Assert.Equal(1, result.GetProperty("linked").GetInt32());
        Assert.Empty(await Pending(api));
    }

    [Fact]
    public async Task InstallmentBoughtBeforeHistory_CreatesOnlyRemainingInstallments()
    {
        var api = fx.NewUser();
        var card = await CreateCard(api);
        var acc = await CardAccount(api, card);
        var cat = await CategoryId(api, "Compras");
        await ImportFile(api, acc, "date,title,amount\n2026-09-10,Celular - Parcela 4/6,250.00\n", "nubank-card", "2027-01");
        var record = (await Pending(api)).Single();
        await api.PostAsync("/api/v1/reconciliation/approve", new { items = new[] { new { recordId = record.Id(), action = "Create", categoryId = cat } } });

        Assert.Equal(75000, (await api.GetAsync($"/api/v1/cards/{card}")).Cents("debtCents"));
        var months = (await api.GetAsync($"/api/v1/cards/{card}/statements")).EnumerateArray().Select(s => s.GetProperty("month").GetString());
        Assert.Equal(["2027-01", "2027-02", "2027-03"], months);
    }

    [Fact]
    public async Task BillPaymentInAccountStatement_BecomesStatementPayment_NotExpense()
    {
        var api = fx.NewUser();
        var acc = await CreateAccount(api, "Nubank Conta", 100000);
        var card = await CreateCard(api);
        await Purchase(api, card, 20000, 1);
        var statement = (await api.GetAsync($"/api/v1/cards/{card}/statements")).EnumerateArray().Single().Id();
        await ImportFile(api, acc, "Data,Valor,Identificador,Descrição\n10/01/2027,-200.00,7c000000-0000-0000-0000-000000000001,Pagamento de fatura\n", "nubank");
        var record = (await Pending(api)).Single();
        var expenseBefore = (await api.GetAsync("/api/v1/reports/income-expense?from=2026-01-01&to=2027-12-31")).Cents("expenseCents");

        await api.PostAsync("/api/v1/reconciliation/approve", new { items = new[] { new { recordId = record.Id(), action = "Create", statementId = statement } } });

        Assert.Equal(0, (await api.GetAsync($"/api/v1/cards/{card}")).Cents("debtCents"));
        Assert.Equal(80000, (await api.GetAsync($"/api/v1/accounts/{acc}/balance?asOf=2027-12-31")).Cents("balanceCents"));
        Assert.Equal(expenseBefore, (await api.GetAsync("/api/v1/reports/income-expense?from=2026-01-01&to=2027-12-31")).Cents("expenseCents"));
    }

    [Fact]
    public async Task CardBillImport_RequiresStatementMonth()
    {
        var api = fx.NewUser();
        var card = await CreateCard(api);
        var acc = await CardAccount(api, card);
        await api.PostAsync("/api/v1/imports/preview", new { accountId = acc, csvText = "date,title,amount\n2026-12-05,Mercado,45.90\n", preset = "nubank-card" }, HttpStatusCode.UnprocessableEntity);
    }
}
