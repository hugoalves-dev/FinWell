namespace FinWell.Application.Model;

public enum LedgerAccountType { Asset, Liability, Equity, Income, Expense }

public sealed class LedgerAccount : Entity
{
    public required string Name { get; set; }
    public LedgerAccountType Type { get; set; }

    /// <summary>Stable code for system accounts (e.g. "equity:opening"); null for user accounts.</summary>
    public string? SystemCode { get; set; }
}

public enum EntrySource { Manual, Import, Mcp, Schedule, System }

/// <summary>Balanced double-entry record. Immutable once written; corrections are reversals.</summary>
public sealed class JournalEntry : Entity
{
    public DateOnly EffectiveDate { get; set; }
    public required string Description { get; set; }
    public EntrySource Source { get; set; }
    public required string Actor { get; set; }
    public Guid? ReversalOfId { get; set; }
    public List<Posting> Postings { get; set; } = [];
}

public sealed class Posting : Entity
{
    public Guid JournalEntryId { get; set; }
    public Guid LedgerAccountId { get; set; }

    /// <summary>Signed amount: positive = debit, negative = credit.</summary>
    public long AmountCents { get; set; }

    /// <summary>Copy of the entry's effective date, for balance queries.</summary>
    public DateOnly EffectiveDate { get; set; }
}
