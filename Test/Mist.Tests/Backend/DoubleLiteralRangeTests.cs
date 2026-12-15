// Mist has no exponent notation, so a written-out real literal past double.MaxValue is the one way source could
// reach a non-finite double, and C# has no literal to emit for one: the binder must refuse it (MIST0377).

using Mist.ProgramModel.Construction.Binding.Expressions;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class DoubleLiteralRangeTests
{
    private static readonly string PastTheLargestDouble = "1" + new string('0', 309);

    private static readonly string TheLargestDouble = "17976931348623157" + new string('0', 292);

    [Theory]
    [InlineData(".0")]
    [InlineData(".0d")]
    [InlineData("D")]
    public void ADoubleLiteralPastTheLargestDouble_HasNoValue(string tail)
    {
        var (value, type) = LiteralBinder.RealValue(PastTheLargestDouble + tail);

        Assert.Null(value);
        Assert.Equal("Double", type.Name);
    }

    [Fact]
    public void TheLargestDoubleWrittenOut_IsThatDouble()
    {
        Assert.Equal(double.MaxValue, LiteralBinder.RealValue(TheLargestDouble + ".0").Value);
    }
}