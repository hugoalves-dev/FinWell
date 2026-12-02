using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FinWell.Application.Abstractions;
using FinWell.Application.Accounts;
using FinWell.Application.Audit;
using FinWell.Application.Cards;
using FinWell.Application.Common;
using FinWell.Application.Imports;
using FinWell.Application.Model;
using FinWell.Application.Reservations;
using FinWell.Application.Schedules;
using FinWell.Application.Transactions;
using Microsoft.EntityFrameworkCore;

namespace FinWell.Application.PendingActions;

public static class ActionKinds
{
    public const string Transaction = "transaction";
    public const string Transfer = "transfer";
    public const string CardPurchase = "card_purchase";
    public const string StatementPayment = "statement_payment";
    public const string BudgetAllocation = "budget_allocation";
    public const string Schedule = "schedule";
    public const string Reconciliation = "reconciliation";

    public static readonly IReadOnlySet<string> All = new HashSet<string>
        { Transaction, Transfer, CardPurchase, StatementPayment, BudgetAllocation, Schedule, Reconciliation };
}

public sealed record CardPurchaseProposal(Guid CardId, PurchaseRequest Purchase);

public sealed record StatementPaymentProposal(Guid StatementId, PayStatementRequest Payment);

public sealed record ProposeRequest(string Kind, JsonElement Payload);

/// <summary>Financial position used to show the effect of a proposal; it also detects state changes before approval.</summary>
public sealed record ImpactDto(long RealCashCents, long FreeCashAfterReservationsCents, long CardDebtCents, IReadOnlyList<string> Notes);

public sealed record PendingActionDto(
    Guid ActionId, string Kind, string Summary, PendingActionStatus Status, string ProposedBy, DateTimeOffset CreatedAt, DateTimeOffset ExpiresAt,
    ImpactDto ImpactBefore, ImpactDto ImpactAfter, JsonElement Payload, JsonElement? Result, string? Error, string? DecidedBy);

/// <summary>
/// Agent writes are proposals. Nothing financial happens until an authenticated human approves in the UI.
/// Approval re-validates the payload hash, expiry and the financial state; if anything changed the proposal
/// becomes stale and must be proposed again. Execution happens once (status guard + idempotent endpoint).
/// </summary>
public sealed class PendingActionService(
    IFinWellDb db, RequestContext request, IClock clock, AuditService audit,
    AccountService accounts, ReservationService reservations, CardService cards, TransactionService transactions,
    StatementService statements, ScheduleService schedules, ReconciliationService reconciliation)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(24);

    public async Task<PendingActionDto> ProposeAsync(ProposeRequest req, CancellationToken ct = default)
    {
        if (!ActionKinds.All.Contains(req.Kind)) throw AppException.Invalid($"Tipo de proposta desconhecido: {req.Kind}.");
        var payloadJson = req.Payload.GetRawText();
        if (payloadJson.Length > 32_000) throw AppException.Invalid("Proposta muito grande.");
        var before = await CurrentImpactAsync(ct);
        var (after, summary) = await SimulateAsync(req.Kind, req.Payload, before, ct);
        var action = new PendingAction
        {
            Kind = req.Kind,
            PayloadJson = payloadJson,
            PayloadHash = Hash(req.Kind, payloadJson),
            ImpactJson = JsonSerializer.Serialize(new StoredImpact(before, after), JsonDefaults.Options),
            Summary = summary,
            ProposedBy = $"{request.Channel.ToString().ToLowerInvariant()}:{request.Actor}",
            ExpiresAt = clock.UtcNow + Lifetime,
            Status = PendingActionStatus.Pending,
        };
        db.PendingActions.Add(action);
        audit.Record("pending_action.propose", nameof(PendingAction), action.Id, new { req.Kind, summary });
        await db.SaveChangesAsync(ct);
        return ToDto(action);
    }

    public async Task<PendingActionDto> ApproveAsync(Guid id, CancellationToken ct = default)
    {
        var action = await RequireAsync(id, ct);
        if (action.Status != PendingActionStatus.Pending) throw AppException.Conflict($"Proposta já está como {action.Status}.");
        if (request.Channel != Channel.Web) throw new AppException(403, "forbidden", "Propostas só podem ser aprovadas pela interface.");

        string? conflict = null;
        if (clock.UtcNow > action.ExpiresAt)
        {
            action.Status = PendingActionStatus.Expired;
            conflict = "Proposta expirada. Peça ao agente para propor novamente.";
        }
        else if (Hash(action.Kind, action.PayloadJson) != action.PayloadHash)
        {
            action.Status = PendingActionStatus.Stale;
            conflict = "Conteúdo da proposta não confere.";
        }
        else
        {
            var stored = JsonSerializer.Deserialize<StoredImpact>(action.ImpactJson, JsonDefaults.Options)!;
            var now = await CurrentImpactAsync(ct);
            if (!SamePosition(stored.Before, now))
            {
                action.Status = PendingActionStatus.Stale;
                conflict = "A posição financeira mudou desde a proposta. Uma nova proposta é necessária.";
            }
        }
        if (conflict is not null)
        {
            action.DecidedBy = request.Actor;
            action.DecidedAt = clock.UtcNow;
            audit.Record("pending_action.refuse", nameof(PendingAction), id, new { action.Status });
            await db.SaveChangesAsync(ct);
            throw AppException.Conflict(conflict);
        }

        await using var tx = await db.BeginTransactionIfNoneAsync(ct);
        var result = await ExecuteAsync(action.Kind, JsonDocument.Parse(action.PayloadJson).RootElement, ct);
        action.Status = PendingActionStatus.Executed;
        action.DecidedBy = request.Actor;
        action.DecidedAt = clock.UtcNow;
        action.ResultJson = JsonSerializer.Serialize(result, JsonDefaults.Options);
        audit.Record("pending_action.approve", nameof(PendingAction), id, new { action.Kind });
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw AppException.Conflict("A proposta foi decidida em paralelo.");
        }
        if (tx is not null) await tx.CommitAsync(ct);
        return ToDto(action);
    }

    public async Task<PendingActionDto> RejectAsync(Guid id, CancellationToken ct = default)
    {
        var action = await RequireAsync(id, ct);
        if (action.Status != PendingActionStatus.Pending) throw AppException.Conflict($"Proposta já está como {action.Status}.");
        action.Status = PendingActionStatus.Rejected;
        action.DecidedBy = request.Actor;
        action.DecidedAt = clock.UtcNow;
        audit.Record("pending_action.reject", nameof(PendingAction), id);
        await db.SaveChangesAsync(ct);
        return ToDto(action);
    }

    public async Task<IReadOnlyList<PendingActionDto>> ListAsync(PendingActionStatus? status, CancellationToken ct = default) =>
        (await db.PendingActions.AsNoTracking().Where(a => status == null || a.Status == status)
            .OrderByDescending(a => a.CreatedAt).Take(200).ToListAsync(ct)).Select(ToDto).ToList();

    public async Task<PendingActionDto> GetAsync(Guid id, CancellationToken ct = default) => ToDto(await RequireAsync(id, ct));

    public async Task<int> ExpireAsync(CancellationToken ct = default)
    {
        var now = clock.UtcNow;
        var expired = await db.PendingActions.Where(a => a.Status == PendingActionStatus.Pending && a.ExpiresAt < now).ToListAsync(ct);
        foreach (var a in expired) a.Status = PendingActionStatus.Expired;
        await db.SaveChangesAsync(ct);
        return expired.Count;
    }

    private async Task<ImpactDto> CurrentImpactAsync(CancellationToken ct)
    {
        var cash = await accounts.CashPositionAsync(DateOnly.MaxValue, ct);
        var reserved = await reservations.TotalReservedAsync(ct);
        long debt = 0;
        foreach (var card in await db.CreditCards.AsNoTracking().ToListAsync(ct)) debt += await cards.DebtAsync(card, ct);
        return new ImpactDto(cash.RealCashCents, cash.FreeCashCents - reserved, debt, []);
    }

    private static bool SamePosition(ImpactDto a, ImpactDto b) =>
        a.RealCashCents == b.RealCashCents && a.FreeCashAfterReservationsCents == b.FreeCashAfterReservationsCents && a.CardDebtCents == b.CardDebtCents;

    private async Task<(ImpactDto After, string Summary)> SimulateAsync(string kind, JsonElement payload, ImpactDto before, CancellationToken ct)
    {
        switch (kind)
        {
            case ActionKinds.Transaction:
            {
                var r = Parse<CreateTransactionRequest>(payload);
                var account = await accounts.RequireAsync(r.AccountId, ct);
                var signed = r.Kind == TransactionKind.Income ? Guard.Positive(r.AmountCents, "Valor") : -Guard.Positive(r.AmountCents, "Valor");
                var free = account.Liquidity == LiquidityScope.Free ? signed : 0;
                return (before with { RealCashCents = before.RealCashCents + signed, FreeCashAfterReservationsCents = before.FreeCashAfterReservationsCents + free },
                    $"{(signed > 0 ? "Receita" : "Despesa")} de {Brl(Math.Abs(signed))} em {account.Name}: {r.Description}");
            }
            case ActionKinds.Transfer:
            {
                var r = Parse<TransferRequest>(payload);
                var from = await accounts.RequireAsync(r.FromAccountId, ct);
                var to = await accounts.RequireAsync(r.ToAccountId, ct);
                var amount = Guard.Positive(r.AmountCents, "Valor");
                var freeDelta = (to.Liquidity == LiquidityScope.Free && to.IsCash ? amount : 0) - (from.Liquidity == LiquidityScope.Free ? amount : 0);
                var realDelta = (to.IsCash ? amount : 0) - amount;
                return (before with { RealCashCents = before.RealCashCents + realDelta, FreeCashAfterReservationsCents = before.FreeCashAfterReservationsCents + freeDelta },
                    $"Transferência de {Brl(amount)} de {from.Name} para {to.Name}");
            }
            case ActionKinds.CardPurchase:
            {
                var r = Parse<CardPurchaseProposal>(payload);
                var preview = await cards.PreviewAsync(r.CardId, r.Purchase, ct);
                var card = await cards.RequireAsync(r.CardId, ct);
                return (before with { CardDebtCents = before.CardDebtCents + r.Purchase.TotalCents, Notes = [$"Primeira fatura {preview.FirstStatementMonth}", preview.ExceedsLimit ? "Excede o limite informado" : "Dentro do limite"] },
                    $"Compra no {card.Name}: {r.Purchase.Description}, {Brl(r.Purchase.TotalCents)} em {r.Purchase.InstallmentCount}x");
            }
            case ActionKinds.StatementPayment:
            {
                var r = Parse<StatementPaymentProposal>(payload);
                var st = await statements.GetAsync(r.StatementId, ct);
                var amount = Guard.Positive(r.Payment.AmountCents, "Valor");
                return (before with { RealCashCents = before.RealCashCents - amount, FreeCashAfterReservationsCents = before.FreeCashAfterReservationsCents - amount + Math.Min(amount, st.CoverageCents), CardDebtCents = before.CardDebtCents - amount },
                    $"Pagamento de {Brl(amount)} da fatura {st.CardName} {st.Month}");
            }
            case ActionKinds.BudgetAllocation:
            {
                var r = Parse<AllocateRequest>(payload);
                var amount = Guard.Positive(r.AmountCents, "Valor");
                return (before with { FreeCashAfterReservationsCents = before.FreeCashAfterReservationsCents - amount }, $"Reservar {Brl(amount)} ({r.Kind})");
            }
            case ActionKinds.Schedule:
            {
                var r = Parse<ScheduleRequest>(payload);
                return (before with { Notes = ["Cria apenas previsões; nenhum lançamento real até confirmar."] },
                    $"Recorrência '{r.Name}' de {Brl(r.AmountCents)} ({r.Frequency})");
            }
            case ActionKinds.Reconciliation:
            {
                var r = Parse<ApproveRequest>(payload);
                return (before with { Notes = ["O efeito depende dos itens; revise cada vínculo."] }, $"Conciliar {r.Items.Count} registro(s) importado(s)");
            }
            default:
                throw AppException.Invalid("Tipo de proposta desconhecido.");
        }
    }

    private async Task<object> ExecuteAsync(string kind, JsonElement payload, CancellationToken ct) => kind switch
    {
        ActionKinds.Transaction => await transactions.CreateAsync(Parse<CreateTransactionRequest>(payload), EntrySource.Mcp, ct),
        ActionKinds.Transfer => await transactions.TransferAsync(Parse<TransferRequest>(payload), EntrySource.Mcp, ct),
        ActionKinds.CardPurchase => await ExecutePurchase(Parse<CardPurchaseProposal>(payload), ct),
        ActionKinds.StatementPayment => await ExecutePayment(Parse<StatementPaymentProposal>(payload), ct),
        ActionKinds.BudgetAllocation => await reservations.AllocateAsync(Parse<AllocateRequest>(payload), ct),
        ActionKinds.Schedule => await schedules.CreateAsync(Parse<ScheduleRequest>(payload), ct),
        ActionKinds.Reconciliation => await reconciliation.ApproveAsync(Parse<ApproveRequest>(payload), ct),
        _ => throw AppException.Invalid("Tipo de proposta desconhecido."),
    };

    private Task<PurchaseDto> ExecutePurchase(CardPurchaseProposal p, CancellationToken ct) => cards.PurchaseAsync(p.CardId, p.Purchase, EntrySource.Mcp, ct);

    private Task<StatementPaymentDto> ExecutePayment(StatementPaymentProposal p, CancellationToken ct) => statements.PayAsync(p.StatementId, p.Payment, EntrySource.Mcp, ct);

    private static T Parse<T>(JsonElement payload)
    {
        try
        {
            return payload.Deserialize<T>(JsonDefaults.Options) ?? throw AppException.Invalid("Proposta vazia.");
        }
        catch (JsonException e)
        {
            throw AppException.Invalid($"Proposta inválida: {e.Message}");
        }
    }

    private async Task<PendingAction> RequireAsync(Guid id, CancellationToken ct) =>
        await db.PendingActions.FirstOrDefaultAsync(a => a.Id == id, ct) ?? throw AppException.NotFound("Proposta");

    private static string Hash(string kind, string payload) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{kind}\n{payload}")));

    private static string Brl(long cents) => (cents / 100m).ToString("C", System.Globalization.CultureInfo.GetCultureInfo("pt-BR"));

    private static PendingActionDto ToDto(PendingAction a)
    {
        var impact = JsonSerializer.Deserialize<StoredImpact>(a.ImpactJson, JsonDefaults.Options)!;
        return new PendingActionDto(a.Id, a.Kind, a.Summary, a.Status, a.ProposedBy, a.CreatedAt, a.ExpiresAt, impact.Before, impact.After,
            JsonDocument.Parse(a.PayloadJson).RootElement.Clone(),
            a.ResultJson is null ? null : JsonDocument.Parse(a.ResultJson).RootElement.Clone(), a.Error, a.DecidedBy);
    }

    private sealed record StoredImpact(ImpactDto Before, ImpactDto After);
}
