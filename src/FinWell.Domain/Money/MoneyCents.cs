namespace FinWell.Domain.Money;

/// <summary>Monetary amount in integer cents (BRL in the MVP).</summary>
public readonly record struct MoneyCents(long Value)
{
    /// <summary>Largest integer exactly representable in JSON/JavaScript numbers.</summary>
    public const long MaxSafe = 9_007_199_254_740_991;

    public static MoneyCents Zero => new(0);

    public MoneyCents Validate()
    {
        Ensure(Value);
        return this;
    }

    public static long Ensure(long cents)
    {
        if (cents is > MaxSafe or < -MaxSafe)
            throw new DomainException("Amount exceeds the supported range.");
        return cents;
    }

    public static MoneyCents operator +(MoneyCents a, MoneyCents b) => new(checked(a.Value + b.Value));
    public static MoneyCents operator -(MoneyCents a, MoneyCents b) => new(checked(a.Value - b.Value));
    public static MoneyCents operator -(MoneyCents a) => new(checked(-a.Value));
}
