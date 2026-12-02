using FinWell.Application.Abstractions;
using FinWell.Application.Audit;
using FinWell.Application.Common;
using FinWell.Application.Model;
using FinWell.Domain.Budget;
using Microsoft.EntityFrameworkCore;

namespace FinWell.Application.Accounts;

public sealed record CategoryRequest(
    string Name,
    CategoryKind Kind,
    CategoryPolicy Policy = CategoryPolicy.Tracking,
    bool Rollover = false,
    bool AllowNegativeRollover = false,
    bool MoveToBillCoverage = false,
    Guid? ParentId = null,
    string? Color = null,
    bool Archived = false);

public sealed record CategoryDto(
    Guid Id, string Name, CategoryKind Kind, CategoryPolicy Policy, bool Rollover, bool AllowNegativeRollover,
    bool MoveToBillCoverage, Guid? ParentId, string? Color, bool Archived);

public sealed class CategoryService(IFinWellDb db, AuditService audit)
{
    public async Task<IReadOnlyList<CategoryDto>> ListAsync(CancellationToken ct = default) =>
        (await db.Categories.AsNoTracking().OrderBy(c => c.Kind).ThenBy(c => c.Name).ToListAsync(ct)).Select(ToDto).ToList();

    public async Task<CategoryDto> CreateAsync(CategoryRequest req, CancellationToken ct = default)
    {
        var ledger = new LedgerAccount
        {
            Name = Guard.Text(req.Name, "Nome", 120),
            Type = req.Kind == CategoryKind.Expense ? LedgerAccountType.Expense : LedgerAccountType.Income,
        };
        var category = new Category { Name = ledger.Name, Kind = req.Kind, LedgerAccountId = ledger.Id };
        Apply(category, req);
        db.LedgerAccounts.Add(ledger);
        db.Categories.Add(category);
        audit.Record("category.create", nameof(Category), category.Id, req);
        await db.SaveChangesAsync(ct);
        return ToDto(category);
    }

    public async Task<CategoryDto> UpdateAsync(Guid id, CategoryRequest req, CancellationToken ct = default)
    {
        var category = await RequireAsync(id, ct);
        if (category.Kind != req.Kind) throw AppException.Invalid("Não é possível trocar o tipo da categoria.");
        category.Name = Guard.Text(req.Name, "Nome", 120);
        Apply(category, req);
        audit.Record("category.update", nameof(Category), id, req);
        await db.SaveChangesAsync(ct);
        return ToDto(category);
    }

    public async Task<Category> RequireAsync(Guid id, CancellationToken ct = default) =>
        await db.Categories.FirstOrDefaultAsync(c => c.Id == id, ct) ?? throw AppException.NotFound("Categoria");

    private static void Apply(Category c, CategoryRequest req)
    {
        if (req.Kind == CategoryKind.Income && req.Policy is not CategoryPolicy.Tracking)
            throw AppException.Invalid("Categorias de receita usam apenas acompanhamento.");
        c.Policy = req.Policy;
        c.Rollover = req.Rollover;
        c.AllowNegativeRollover = req.Rollover && req.AllowNegativeRollover;
        c.MoveToBillCoverage = req.MoveToBillCoverage;
        c.ParentId = req.ParentId;
        c.Color = req.Color;
        c.Archived = req.Archived;
    }

    public static CategoryDto ToDto(Category c) =>
        new(c.Id, c.Name, c.Kind, c.Policy, c.Rollover, c.AllowNegativeRollover, c.MoveToBillCoverage, c.ParentId, c.Color, c.Archived);
}
