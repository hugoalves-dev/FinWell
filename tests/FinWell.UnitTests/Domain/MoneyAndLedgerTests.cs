using FinWell.Domain;
using FinWell.Domain.Ledger;
using FinWell.Domain.Money;

namespace FinWell.UnitTests.Domain;

public class MoneyAndLedgerTests
{
    [Fact]
    public void Split_EvenTotal_ProducesEqualInstallments()
    {
        var parts = InstallmentSplitter.Split(120000, 6);
        Assert.Equal(new long[] { 20000, 20000, 20000, 20000, 20000, 20000 }, parts);
    }

    [Fact]
    public void Split_UnevenTotal_FirstInstallmentTakesTheWholeRemainder()
    {
        var parts = InstallmentSplitter.Split(10000, 3);
        Assert.Equal(new long[] { 3334, 3333, 3333 }, parts);
        Assert.Equal(10000, parts.Sum());
    }

    [Theory]
    [InlineData(95000, 7, 13574, 13571)] // Nubank: R$ 950,00 em 7x = 135,74 + 6 × 135,71
    [InlineData(12990, 4, 3249, 3247)]   // Nubank: R$ 129,90 em 4x = 32,49 + 3 × 32,47
    public void Split_MatchesBrazilianIssuers(long total, int count, long first, long others)
    {
        var parts = InstallmentSplitter.Split(total, count);
        Assert.Equal(first, parts[0]);
        Assert.All(parts.Skip(1), p => Assert.Equal(others, p));
    }

    [Theory]
    [InlineData(1, 7)]
    [InlineData(99999, 12)]
    [InlineData(5, 7)]
    public void Split_AlwaysSumsToTotal(long total, int count)
    {
        Assert.Equal(total, InstallmentSplitter.Split(total, count).Sum());
    }

    [Fact]
    public void Split_InvalidCount_Throws()
    {
        Assert.Throws<DomainException>(() => InstallmentSplitter.Split(100, 0));
        Assert.Throws<DomainException>(() => InstallmentSplitter.Split(-100, 2));
    }

    [Fact]
    public void Money_BeyondJsSafeInteger_Throws()
    {
        Assert.Throws<DomainException>(() => new MoneyCents(9_007_199_254_740_992).Validate());
        new MoneyCents(9_007_199_254_740_991).Validate();
    }

    [Fact]
    public void JournalEntry_Unbalanced_Throws()
    {
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        Assert.Throws<DomainException>(() =>
            JournalLines.Validate([new(a, 100), new(b, -99)]));
        Assert.Throws<DomainException>(() => JournalLines.Validate([new(a, 0)]));
    }

    [Fact]
    public void JournalEntry_Reverse_NegatesEachLine()
    {
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var lines = new List<JournalLine> { new(a, 500), new(b, -500) };
        var reversed = JournalLines.Reverse(lines);
        Assert.Equal(0, reversed.Sum(l => l.AmountCents));
        Assert.Equal(-500, reversed.Single(l => l.LedgerAccountId == a).AmountCents);
        Assert.Equal(500, reversed.Single(l => l.LedgerAccountId == b).AmountCents);
    }
}
