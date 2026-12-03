using System.Net;
using FinWell.IntegrationTests.Infrastructure;
using static FinWell.IntegrationTests.AccountsAndTransactionsTests;
using static FinWell.IntegrationTests.CardsTests;

namespace FinWell.IntegrationTests;

/// <summary>A card created by mistake can be deleted; a card with any history cannot (it can only be closed).</summary>
[Collection("db")]
public class CardDeletionTests(PostgresFixture fx)
{
    [Fact]
    public async Task UnusedCard_IsDeleted_WithItsAccount()
    {
        var api = fx.NewUser();
        var keep = await CreateCard(api);
        var mistake = await CreateCard(api);
        var mistakeAccount = (await api.GetAsync($"/api/v1/cards/{mistake}")).GetProperty("accountId").GetGuid();
        // Opening the statements page creates nothing that blocks deletion.
        await api.GetAsync($"/api/v1/cards/{mistake}/statements");

        await api.DeleteAsync($"/api/v1/cards/{mistake}");

        var cards = (await api.GetAsync("/api/v1/cards")).EnumerateArray().Select(c => c.Id()).ToArray();
        Assert.Equal([keep], cards);
        var accounts = (await api.GetAsync("/api/v1/accounts")).EnumerateArray().Select(a => a.Id());
        Assert.DoesNotContain(mistakeAccount, accounts);
        await api.DeleteAsync($"/api/v1/cards/{mistake}", HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task CardWithPurchases_CannotBeDeleted()
    {
        var api = fx.NewUser();
        var card = await CreateCard(api);
        await api.PostAsync($"/api/v1/cards/{card}/purchases",
            new { purchasedOn = "2026-12-01", totalCents = 10000, installmentCount = 1, description = "Mercado", categoryId = await CategoryId(api, "Compras") },
            HttpStatusCode.Created);

        var problem = await api.DeleteAsync($"/api/v1/cards/{card}", HttpStatusCode.Conflict);
        Assert.Contains("Encerr", problem.GetProperty("detail").GetString());
        Assert.Single((await api.GetAsync("/api/v1/cards")).EnumerateArray());
    }

    [Fact]
    public async Task CardWithImportedRecords_CannotBeDeleted()
    {
        var api = fx.NewUser();
        var card = await CreateCard(api);
        var account = (await api.GetAsync($"/api/v1/cards/{card}")).GetProperty("accountId").GetGuid();
        var preview = await api.PostAsync("/api/v1/imports/preview",
            new { accountId = account, csvText = "date,title,amount\n2026-12-01,Mercado,10.00\n", preset = "nubank-card", statementMonth = "2027-01" });
        await api.PostAsync($"/api/v1/imports/{preview.Id()}/confirm", new { });

        await api.DeleteAsync($"/api/v1/cards/{card}", HttpStatusCode.Conflict);
    }
}
