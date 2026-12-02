using FinWell.Application.Abstractions;
using FinWell.Application.Model;
using FinWell.Domain.Budget;
using Microsoft.EntityFrameworkCore;

namespace FinWell.Application.Workspaces;

/// <summary>Maps an authenticated identity to its workspace, creating it with default categories on first access.</summary>
public sealed class WorkspaceProvisioner(IFinWellDb db, IClock clock)
{
    private static readonly (string Name, CategoryKind Kind, CategoryPolicy Policy)[] Defaults =
    [
        ("Moradia", CategoryKind.Expense, CategoryPolicy.MonthlyCap),
        ("Alimentação", CategoryKind.Expense, CategoryPolicy.MonthlyCap),
        ("Mercado", CategoryKind.Expense, CategoryPolicy.MonthlyCap),
        ("Transporte", CategoryKind.Expense, CategoryPolicy.MonthlyCap),
        ("Saúde", CategoryKind.Expense, CategoryPolicy.Tracking),
        ("Educação", CategoryKind.Expense, CategoryPolicy.Tracking),
        ("Lazer", CategoryKind.Expense, CategoryPolicy.MonthlyCap),
        ("Assinaturas", CategoryKind.Expense, CategoryPolicy.MonthlyCap),
        ("Compras", CategoryKind.Expense, CategoryPolicy.Tracking),
        ("Financiamentos", CategoryKind.Expense, CategoryPolicy.Tracking),
        ("Outros", CategoryKind.Expense, CategoryPolicy.Tracking),
        ("Salário", CategoryKind.Income, CategoryPolicy.Tracking),
        ("Outras receitas", CategoryKind.Income, CategoryPolicy.Tracking),
    ];

    public async Task<Workspace> GetOrCreateAsync(string email, CancellationToken ct = default)
    {
        var normalized = email.Trim().ToLowerInvariant();
        var ws = await db.Workspaces.FirstOrDefaultAsync(w => w.OwnerEmail == normalized, ct);
        if (ws is not null) return ws;

        ws = new Workspace { OwnerEmail = normalized, Name = "FinWell", CreatedAt = clock.UtcNow };
        db.Workspaces.Add(ws);
        foreach (var (name, kind, policy) in Defaults)
        {
            var ledger = new LedgerAccount
            {
                WorkspaceId = ws.Id,
                Name = name,
                Type = kind == CategoryKind.Expense ? LedgerAccountType.Expense : LedgerAccountType.Income,
            };
            db.LedgerAccounts.Add(ledger);
            db.Categories.Add(new Category { WorkspaceId = ws.Id, Name = name, Kind = kind, Policy = policy, LedgerAccountId = ledger.Id });
        }
        try
        {
            await db.SaveChangesAsync(ct);
            return ws;
        }
        catch (Exception e) when (db.IsUniqueViolation(e))
        {
            // Another request provisioned it concurrently.
            db.ClearChanges();
            return await db.Workspaces.AsNoTracking().FirstAsync(w => w.OwnerEmail == normalized, ct);
        }
    }
}
