using FinWell.Application.Cards;
using FinWell.Application.Model;
using FinWell.Host.Http;

namespace FinWell.Host.Endpoints;

public static class CardEndpoints
{
    public static RouteGroupBuilder MapCardEndpoints(this RouteGroupBuilder api)
    {
        var cards = api.MapGroup("/cards").WithTags("Cartões");
        cards.MapGet("/", (CardService s, CancellationToken ct) => s.ListAsync(ct));
        cards.MapPost("/", async (CreateCardRequest req, CardService s, CancellationToken ct) =>
        {
            var dto = await s.CreateAsync(req, ct);
            return TypedResults.Created($"/api/v1/cards/{dto.Id}", dto);
        }).Idempotent();
        cards.MapGet("/{id:guid}", (Guid id, CardService s, CancellationToken ct) => s.GetAsync(id, ct));
        cards.MapPut("/{id:guid}", (Guid id, UpdateCardRequest req, CardService s, CancellationToken ct) => s.UpdateAsync(id, req, ct));
        cards.MapDelete("/{id:guid}", async (Guid id, CardService s, CancellationToken ct) =>
        {
            await s.DeleteAsync(id, ct);
            return TypedResults.NoContent();
        });
        cards.MapPut("/{id:guid}/issuer-limit", (Guid id, IssuerLimitRequest req, CardService s, CancellationToken ct) => s.SetIssuerLimitAsync(id, req, ct));
        cards.MapGet("/{id:guid}/statements", (Guid id, StatementService s, CancellationToken ct) => s.SummariesAsync(id, ct));
        cards.MapGet("/{id:guid}/purchases", (Guid id, PurchaseStatus? status, CardService s, CancellationToken ct) => s.ListPurchasesAsync(id, status, ct));
        cards.MapPost("/{id:guid}/purchases/preview", (Guid id, PurchaseRequest req, CardService s, CancellationToken ct) => s.PreviewAsync(id, req, ct));
        cards.MapPost("/{id:guid}/purchases", async (Guid id, PurchaseRequest req, CardService s, CancellationToken ct) =>
        {
            var dto = await s.PurchaseAsync(id, req, EntrySource.Manual, ct);
            return TypedResults.Created($"/api/v1/purchases/{dto.Id}", dto);
        }).Idempotent();

        var purchases = api.MapGroup("/purchases").WithTags("Cartões");
        purchases.MapGet("/{id:guid}", (Guid id, CardService s, CancellationToken ct) => s.GetPurchaseAsync(id, ct));
        purchases.MapPost("/{id:guid}/confirm", async (Guid id, ConfirmPlannedRequest? req, CardService s, CancellationToken ct) =>
            TypedResults.Ok(await s.ConfirmPlannedAsync(id, req?.PurchasedOn, ct))).Idempotent();
        purchases.MapPost("/{id:guid}/cancel", async (Guid id, CancelPurchaseRequest req, CardService s, CancellationToken ct) =>
            TypedResults.Ok(await s.CancelAsync(id, req, EntrySource.Manual, ct))).Idempotent();

        purchases.MapPost("/{id:guid}/correct-cycle", async (Guid id, CorrectPurchaseCycleRequest req, CardService s, CancellationToken ct) =>
            TypedResults.Ok(await s.CorrectCycleAsync(id, req, EntrySource.Manual, ct))).Idempotent();

        var statements = api.MapGroup("/statements").WithTags("Faturas");
        statements.MapGet("/", (StatementService s, CancellationToken ct) => s.SummariesAsync(null, ct));
        statements.MapGet("/{id:guid}", (Guid id, StatementService s, CancellationToken ct) => s.GetAsync(id, ct));
        statements.MapPost("/{id:guid}/payments", async (Guid id, PayStatementRequest req, StatementService s, CancellationToken ct) =>
            TypedResults.Created($"/api/v1/statements/{id}", await s.PayAsync(id, req, EntrySource.Manual, ct))).Idempotent();
        statements.MapPost("/{id:guid}/adjustments", async (Guid id, AdjustmentRequest req, StatementService s, CancellationToken ct) =>
            TypedResults.Created($"/api/v1/statements/{id}", await s.AdjustAsync(id, req, EntrySource.Manual, ct))).Idempotent();
        return api;
    }
}

public sealed record ConfirmPlannedRequest(DateOnly? PurchasedOn);
