using FinWell.Application.Abstractions;
using FinWell.Application.Model;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FinWell.IntegrationTests.Infrastructure;

[Collection("db")]
public class PersistenceTests(PostgresFixture fx)
{
    private static (CreditCard card, Statement st, CardPurchase purchase) SeedCard(IFinWellDb db)
    {
        var ledger = new LedgerAccount { Name = "Card", Type = LedgerAccountType.Liability };
        var expense = new LedgerAccount { Name = "Food", Type = LedgerAccountType.Expense };
        var account = new Account { Name = "Card", Kind = AccountKind.CreditCard, LedgerAccountId = ledger.Id };
        var category = new Category { Name = "Food", Kind = CategoryKind.Expense, LedgerAccountId = expense.Id };
        var card = new CreditCard { Name = "Card", Issuer = "Bank", AccountId = account.Id, ClosingDay = 3, DueDay = 10 };
        var st = new Statement { CardId = card.Id, Month = new DateOnly(2027, 1, 1), ClosingDate = new DateOnly(2027, 1, 3), DueDate = new DateOnly(2027, 1, 10), PeriodStart = new DateOnly(2026, 12, 3) };
        var purchase = new CardPurchase { CardId = card.Id, Description = "x", TotalCents = 100, InstallmentCount = 2, CategoryId = category.Id, PurchasedOn = new DateOnly(2026, 12, 1), FirstStatementMonth = st.Month };
        db.LedgerAccounts.AddRange(ledger, expense);
        db.Accounts.Add(account);
        db.Categories.Add(category);
        db.CreditCards.Add(card);
        db.Statements.Add(st);
        db.CardPurchases.Add(purchase);
        return (card, st, purchase);
    }

    [Fact]
    public async Task DuplicateInstallmentNumber_IsRejectedByDatabase()
    {
        var ws = await fx.NewWorkspaceAsync();
        await fx.InWorkspaceAsync(ws, async sp =>
        {
            var db = sp.GetRequiredService<IFinWellDb>();
            var (_, st, purchase) = SeedCard(db);
            db.Installments.Add(new Installment { PurchaseId = purchase.Id, Number = 1, AmountCents = 50, StatementId = st.Id });
            db.Installments.Add(new Installment { PurchaseId = purchase.Id, Number = 1, AmountCents = 50, StatementId = st.Id });
            var ex = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
            Assert.True(db.IsUniqueViolation(ex));
        });
    }

    [Fact]
    public async Task QueryFilter_IsolatesWorkspaces()
    {
        var a = await fx.NewWorkspaceAsync();
        var b = await fx.NewWorkspaceAsync();
        await fx.InWorkspaceAsync(a, async sp =>
        {
            var db = sp.GetRequiredService<IFinWellDb>();
            db.LedgerAccounts.Add(new LedgerAccount { Name = "A only", Type = LedgerAccountType.Asset });
            await db.SaveChangesAsync();
        });
        var countInB = await fx.InWorkspaceAsync(b, sp => sp.GetRequiredService<IFinWellDb>().LedgerAccounts.CountAsync());
        var countInA = await fx.InWorkspaceAsync(a, sp => sp.GetRequiredService<IFinWellDb>().LedgerAccounts.CountAsync());
        Assert.Equal(0, countInB);
        Assert.Equal(1, countInA);
    }

    [Fact]
    public async Task JournalEntries_AreAppendOnly()
    {
        var ws = await fx.NewWorkspaceAsync();
        await fx.InWorkspaceAsync(ws, async sp =>
        {
            var db = sp.GetRequiredService<IFinWellDb>();
            var l1 = new LedgerAccount { Name = "a", Type = LedgerAccountType.Asset };
            var l2 = new LedgerAccount { Name = "b", Type = LedgerAccountType.Equity };
            var entry = new JournalEntry { Description = "x", Actor = "t", EffectiveDate = new DateOnly(2026, 12, 1) };
            entry.Postings.Add(new Posting { LedgerAccountId = l1.Id, AmountCents = 10, EffectiveDate = entry.EffectiveDate });
            entry.Postings.Add(new Posting { LedgerAccountId = l2.Id, AmountCents = -10, EffectiveDate = entry.EffectiveDate });
            db.LedgerAccounts.AddRange(l1, l2);
            db.JournalEntries.Add(entry);
            await db.SaveChangesAsync();
            entry.Description = "changed";
            await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
        });
    }
}
