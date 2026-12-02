using FinWell.Domain.Money;

namespace FinWell.Domain.Ledger;

/// <summary>One side of a journal entry. Positive = debit, negative = credit.</summary>
public readonly record struct JournalLine(Guid LedgerAccountId, long AmountCents);

/// <summary>Double-entry invariants: every entry has at least two non-zero lines summing to zero.</summary>
public static class JournalLines
{
    public static IReadOnlyList<JournalLine> Validate(IEnumerable<JournalLine> lines)
    {
        var list = lines.Where(l => l.AmountCents != 0).ToList();
        if (list.Count < 2) throw new DomainException("A journal entry needs at least two non-zero postings.");
        long sum = 0;
        foreach (var l in list)
        {
            MoneyCents.Ensure(l.AmountCents);
            sum = checked(sum + l.AmountCents);
        }
        if (sum != 0) throw new DomainException("Journal entry is not balanced.");
        return list;
    }

    public static IReadOnlyList<JournalLine> Reverse(IEnumerable<JournalLine> lines) =>
        Validate(lines.Select(l => l with { AmountCents = -l.AmountCents }));
}
