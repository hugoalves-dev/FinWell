namespace FinWell.Domain.Money;

public static class InstallmentSplitter
{
    /// <summary>
    /// Splits a total into installments whose sum is exactly the total, the way Brazilian card issuers bill them:
    /// every installment is the total divided and rounded down, and the first one takes all leftover cents
    /// (Nubank: R$ 950,00 in 7x = 135,74 + 6 × 135,71).
    /// </summary>
    public static IReadOnlyList<long> Split(long totalCents, int count)
    {
        if (count is < 1 or > 420) throw new DomainException("Installment count must be between 1 and 420.");
        if (totalCents <= 0) throw new DomainException("Installment total must be positive.");
        MoneyCents.Ensure(totalCents);

        var baseAmount = totalCents / count;
        var parts = Enumerable.Repeat(baseAmount, count).ToArray();
        parts[0] += totalCents % count;
        return parts;
    }
}
