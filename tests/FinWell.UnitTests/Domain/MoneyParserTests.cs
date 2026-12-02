using FinWell.Domain;
using FinWell.Domain.Money;

namespace FinWell.UnitTests.Domain;

public class MoneyParserTests
{
    [Theory]
    [InlineData("1.234,56", 123456)]
    [InlineData("-50", -5000)]
    [InlineData("R$ 0,01", 1)]
    [InlineData("R$ 1.000.000,00", 100000000)]
    [InlineData("45,9", 4590)]
    [InlineData("(10,00)", -1000)]
    [InlineData("10,00-", -1000)]
    [InlineData("1234", 123400)]
    public void ParsesPtBr(string input, long expected) => Assert.Equal(expected, MoneyParser.ParsePtBr(input));

    [Theory]
    [InlineData("abc")]
    [InlineData("")]
    [InlineData("1,234")]
    [InlineData("12.34")]
    [InlineData("1.23,00")]
    [InlineData("99999999999999999,00")]
    public void RejectsInvalid(string input) => Assert.Throws<DomainException>(() => MoneyParser.ParsePtBr(input));

    [Theory]
    [InlineData("1,234.56", 123456)]
    [InlineData("-12.5", -1250)]
    public void ParsesDotDecimal(string input, long expected)
    {
        Assert.True(MoneyParser.TryParse(input, '.', out var cents));
        Assert.Equal(expected, cents);
    }
}
