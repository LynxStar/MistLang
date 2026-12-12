using System.Globalization;
using Mist.ProgramModel;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

/// <summary>
/// An integral constant is boxed as the CLR primitive of its own type, across exactly that type's range.
/// Enum members of a narrow underlying type and the step an increment adds are built from this box, so
/// a row that boxes another primitive or carries another type's bounds mistypes those literals.
/// </summary>
[Trait("Tier", "1")]
public sealed class IntegralConstantBoxRangeTests
{
    [Theory]
    [InlineData("SByte", sbyte.MinValue, sbyte.MaxValue)]
    [InlineData("Int16", short.MinValue, short.MaxValue)]
    [InlineData("UInt16", ushort.MinValue, ushort.MaxValue)]
    [InlineData("Int32", int.MinValue, int.MaxValue)]
    [InlineData("UInt32", uint.MinValue, uint.MaxValue)]
    public void EachBound_IsBoxedAsTheTypesOwnPrimitive(string type, object min, object max)
    {
        var target = new HandBuiltModel().Type(type);

        foreach(var bound in new[] { min, max })
        {
            var boxed = IntegralConstant.Box(Wide(bound), target);

            Assert.IsType(bound.GetType(), boxed);
            Assert.Equal(bound, boxed);
        }
    }

    [Theory]
    [InlineData("SByte", sbyte.MinValue, sbyte.MaxValue)]
    [InlineData("Int16", short.MinValue, short.MaxValue)]
    [InlineData("UInt16", ushort.MinValue, ushort.MaxValue)]
    [InlineData("Int32", int.MinValue, int.MaxValue)]
    [InlineData("UInt32", uint.MinValue, uint.MaxValue)]
    public void OnePastEitherBound_IsNotBoxed(string type, object min, object max)
    {
        var target = new HandBuiltModel().Type(type);

        Assert.Null(IntegralConstant.Box(Wide(min) - 1, target));
        Assert.Null(IntegralConstant.Box(Wide(max) + 1, target));
    }

    private static Int128 Wide(object bound)
    {
        return Int128.Parse(Convert.ToString(bound, CultureInfo.InvariantCulture)!, CultureInfo.InvariantCulture);
    }
}