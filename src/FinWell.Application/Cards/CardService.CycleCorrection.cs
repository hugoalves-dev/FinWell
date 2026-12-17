using FinWell.Application.Common;
using FinWell.Application.Model;
using FinWell.Domain;
using FinWell.Domain.Ledger;
using Microsoft.EntityFrameworkCore;

namespace FinWell.Application.Cards;

public sealed partial class CardService
{
    /// <summary>Corrects the bill allocation without replacing the purchase or posting a journal entry.</summary>
    public async Task<PurchaseDto> CorrectCycleAsync(Guid purchaseId, CorrectPurchaseCycleRequest req,
        EntrySource source = EntrySource.Manual, CancellationToken ct = default)
    {
        if (!YearMonth.TryParse(req.ExpectedFirstStatementMonth, out var expected)
            || !YearMonth.TryParse(req.FirstStatementMonth, out var target))
            throw AppException.Invalid("Informe os meses no formato yyyy-MM.");
        var reason = Guard.Text(req.Reason, "Motivo", 200);
        var purchase = await db.CardPurchases.Include(p => p.Installments).FirstOrDefaultAsync(p => p.Id == purchaseId, ct)
            ?? throw AppException.NotFound("Compra");
        if (purchase.Status != PurchaseStatus.Confirmed || purchase.Installments.Count != purchase.InstallmentCount
            || purchase.Installments.Any(i => i.Cancelled))
            throw AppException.Conflict("Somente compras confirmadas com todas as parcelas ativas podem ser corrigidas.");

        var current = YearMonth.From(purchase.FirstStatementMonth);
        if (current == target) return await GetPurchaseAsync(purchaseId, ct);
        if (current != expected) throw AppException.Conflict("O ciclo da compra mudou. Confira a fatura atual e tente novamente.");
        if (target <= current) throw AppException.Invalid("A nova fatura deve ser posterior à fatura inicial vigente.");
        if (target.Year * 12 + target.Month + purchase.InstallmentCount - 1 > 9999 * 12 + 12)
            throw AppException.Invalid("As parcelas ultrapassam o intervalo de datas permitido.");

        var card = await RequireAsync(purchase.CardId, ct);
        var rules = await RulesAsync(card, ct);
        var installments = purchase.Installments.OrderBy(i => i.Number).ToArray();
        var oldIds = installments.Select(i => i.StatementId).Distinct().ToArray();
        var months = installments.Select(i => target.AddMonths(i.Number - 1)).ToArray();
        var monthDates = months.Select(m => m.FirstDay).ToArray();
        var existing = await db.Statements.Where(s => s.CardId == card.Id && monthDates.Contains(s.Month))
            .ToDictionaryAsync(s => s.Month, ct);
        if (months.Any(m => (existing.TryGetValue(m.FirstDay, out var s) ? s.ClosingDate : rules.For(m).ClosingDate) <= clock.Today))
            throw AppException.Conflict("A nova alocação não pode acrescentar parcelas a faturas fechadas.");

        var linkedIds = installments.Select(i => i.ExternalRecordId).OfType<Guid>().ToArray();
        if (linkedIds.Length > 0)
        {
            var linkedMonths = await (from r in db.ExternalRecords
                join b in db.ImportBatches on r.ImportBatchId equals (Guid?)b.Id
                where linkedIds.Contains(r.Id)
                select new { r.Id, b.StatementMonth }).ToDictionaryAsync(x => x.Id, x => x.StatementMonth, ct);
            for (var i = 0; i < installments.Length; i++)
                if (installments[i].ExternalRecordId is { } linked
                    && (!linkedMonths.TryGetValue(linked, out var bill) || bill != monthDates[i]))
                    throw AppException.Conflict("A nova fatura não confere com um lançamento já conciliado.");
        }

        var totals = await statements.TotalsAsync(oldIds, ct);
        var added = new Dictionary<Guid, long>();
        for (var i = 0; i < installments.Length; i++)
            if (existing.TryGetValue(monthDates[i], out var statement))
                added[statement.Id] = added.GetValueOrDefault(statement.Id) + installments[i].AmountCents;
        foreach (var old in installments.GroupBy(i => i.StatementId))
        {
            var total = totals[old.Key];
            var corrected = total.TotalCents - old.Sum(i => i.AmountCents) + added.GetValueOrDefault(old.Key);
            if (total.PaidCents > 0 && corrected < total.PaidCents)
                throw AppException.Conflict("A correção deixaria uma fatura com pagamento maior que o total.");
        }

        var allocation = new List<object>(installments.Length);
        for (var i = 0; i < installments.Length; i++)
        {
            var installment = installments[i];
            var destination = await statements.GetOrCreateAsync(card, rules, months[i], ct);
            allocation.Add(new { installment.Id, installment.Number, installment.AmountCents, From = installment.StatementId, To = destination.Id });
            installment.StatementId = destination.Id;
        }
        purchase.FirstStatementMonth = target.FirstDay;
        purchase.FirstStatementOverridden = true;
        audit.Record("card.purchase.correct_cycle", nameof(CardPurchase), purchase.Id,
            new { From = current.ToString(), To = target.ToString(), reason, source, allocation });
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw AppException.Conflict("A compra foi alterada por outra operação.");
        }
        return await GetPurchaseAsync(purchase.Id, ct);
    }
}
