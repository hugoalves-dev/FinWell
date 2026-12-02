namespace FinWell.Domain.Money;

public static class InstallmentSplitter
{
    /// <summary>
    /// Splits a total into installments whose sum is exactly the total.
    /// Leftover cents go to the first installments.
    /// </summary>
    public static IReadOnlyList<long> Split(long totalCents, int count)
    {
        if (count is < 1 or > 420) throw new DomainException("Installment count must be between 1 and 420.");
        if (totalCents <= 0) throw new DomainException("Installment total must be positive.");
        MoneyCents.Ensure(totalCents);

        var baseAmount = totalCents / count;
        var remainder = totalCents % count;
        var parts = new long[count];
        for (var i = 0; i < count; i++)
            parts[i] = baseAmount + (i < remainder ? 1 : 0);
        return parts;
    }
}
