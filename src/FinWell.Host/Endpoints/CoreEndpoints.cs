using FinWell.Application.Abstractions;
using FinWell.Application.Accounts;
using FinWell.Application.Model;
using FinWell.Application.Reports;
using FinWell.Application.Transactions;
using FinWell.Host.Http;

namespace FinWell.Host.Endpoints;

public static class CoreEndpoints
{
    public static RouteGroupBuilder MapCoreEndpoints(this RouteGroupBuilder api)
    {
        var accounts = api.MapGroup("/accounts").WithTags("Contas");
        accounts.MapGet("/", (AccountService s, IClock clock, DateOnly? asOf, bool? includeArchived, CancellationToken ct) =>
            s.ListAsync(asOf ?? clock.Today, includeArchived ?? false, ct));
        accounts.MapPost("/", async (CreateAccountRequest req, AccountService s, CancellationToken ct) =>
        {
            var dto = await s.CreateAsync(req, ct);
            return TypedResults.Created($"/api/v1/accounts/{dto.Id}", dto);
        }).Idempotent();
        accounts.MapGet("/cash", (AccountService s, IClock clock, DateOnly? asOf, CancellationToken ct) =>
            s.CashPositionAsync(asOf ?? clock.Today, ct));
        accounts.MapGet("/{id:guid}", (Guid id, AccountService s, IClock clock, DateOnly? asOf, CancellationToken ct) =>
            s.GetAsync(id, asOf ?? clock.Today, ct));
        accounts.MapGet("/{id:guid}/balance", (Guid id, AccountService s, IClock clock, DateOnly? asOf, CancellationToken ct) =>
            s.BalanceAsync(id, asOf ?? clock.Today, ct));
        accounts.MapPost("/{id:guid}/archive", (Guid id, ArchiveRequest req, AccountService s, CancellationToken ct) =>
            s.ArchiveAsync(id, req.Archived, ct));

        var categories = api.MapGroup("/categories").WithTags("Categorias");
        categories.MapGet("/", (CategoryService s, CancellationToken ct) => s.ListAsync(ct));
        categories.MapPost("/", async (CategoryRequest req, CategoryService s, CancellationToken ct) =>
        {
            var dto = await s.CreateAsync(req, ct);
            return TypedResults.Created($"/api/v1/categories/{dto.Id}", dto);
        });
        categories.MapPut("/{id:guid}", (Guid id, CategoryRequest req, CategoryService s, CancellationToken ct) => s.UpdateAsync(id, req, ct));

        var tx = api.MapGroup("/transactions").WithTags("Movimentações");
        tx.MapGet("/", (TransactionService s, CancellationToken ct, Guid? accountId, Guid? categoryId, DateOnly? from, DateOnly? to,
                string? search, TransactionKind? kind, TransactionStatus? status, int? page, int? pageSize) =>
            s.ListAsync(new TransactionQuery(accountId, categoryId, from, to, search, kind, status, page ?? 1, pageSize ?? 50), ct));
        tx.MapGet("/{id:guid}", (Guid id, TransactionService s, CancellationToken ct) => s.GetAsync(id, ct));
        tx.MapPost("/", async (CreateTransactionRequest req, TransactionService s, CancellationToken ct) =>
        {
            var dto = await s.CreateAsync(req, EntrySource.Manual, ct);
            return TypedResults.Created($"/api/v1/transactions/{dto.Id}", dto);
        }).Idempotent();
        tx.MapPost("/{id:guid}/reverse", async (Guid id, ReverseRequest req, TransactionService s, CancellationToken ct) =>
            TypedResults.Ok(await s.ReverseAsync(id, req, EntrySource.Manual, ct))).Idempotent();

        api.MapPost("/transfers", async (TransferRequest req, TransactionService s, CancellationToken ct) =>
        {
            var dto = await s.TransferAsync(req, EntrySource.Manual, ct);
            return TypedResults.Created($"/api/v1/transactions/{dto.Id}", dto);
        }).Idempotent().WithTags("Movimentações");
        api.MapPost("/adjustments", async (AdjustRequest req, TransactionService s, CancellationToken ct) =>
        {
            var dto = await s.AdjustAsync(req, EntrySource.Manual, ct);
            return TypedResults.Created($"/api/v1/transactions/{dto.Id}", dto);
        }).Idempotent().WithTags("Movimentações");

        var reports = api.MapGroup("/reports").WithTags("Relatórios");
        reports.MapGet("/income-expense", (ReportService s, DateOnly from, DateOnly to, CancellationToken ct) => s.IncomeExpenseAsync(from, to, ct));
        reports.MapGet("/spending-by-category", (ReportService s, DateOnly from, DateOnly to, CancellationToken ct) => s.SpendingByCategoryAsync(from, to, ct));
        return api;
    }
}

public sealed record ArchiveRequest(bool Archived);
