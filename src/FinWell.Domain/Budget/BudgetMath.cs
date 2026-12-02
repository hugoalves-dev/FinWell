namespace FinWell.Domain.Budget;

/// <summary>How a category behaves in the budget (FR-03).</summary>
public enum CategoryPolicy { Tracking, MonthlyCap, Envelope, SinkingFund, BillCoverage }

/// <summary>Budget mode of a month: simple tracking, envelopes, or strict zero-based budgeting.</summary>
public enum BudgetMode { Simple, Envelope, StrictZbb }

public static class BudgetMath
{
    /// <summary>Amount carried into the next month. Deficits are only carried when explicitly allowed.</summary>
    public static long Rollover(long priorAvailableCents, bool allowNegative) =>
        allowNegative ? priorAvailableCents : Math.Max(0, priorAvailableCents);

    /// <summary>Remaining spending room: limit plus carried amount minus spending.</summary>
    public static long Available(long limitCents, long rolloverInCents, long spentCents) =>
        checked(limitCents + rolloverInCents - spentCents);
}
