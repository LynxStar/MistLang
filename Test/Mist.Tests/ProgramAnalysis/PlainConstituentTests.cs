using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Patterns;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class PlainConstituentTests
{
    [Theory]
    [InlineData("Int32", "Pos, Int32", true)]
    [InlineData("Pos", "Adult, Int32", true)]
    [InlineData("Int32", "BigPos, Int32", true)]
    [InlineData("Byte", "Pos, Int32", true)]
    [InlineData("Int64", "Pos, Int64", true)]
    [InlineData("Int32", "Pos, Int64", false)]
    [InlineData("Byte", "Pos, Int64", false)]
    [InlineData("Int32", "Pos, String", false)]
    [InlineData("Int32", "Pos, Adult", false)]
    [InlineData("Int32", "SmallByte, Byte", false)]
    [InlineData("Int32", "Pos", false)]
    public void AValueIsTakenByAPlainConstituentOnlyWhereNoRefinedOneWouldHoldIt(string value, string target, bool expected)
    {
        var h = new HandBuiltRefinements();
        var parts = target.Split(", ").Select(named).ToList();

        Assert.Equal(expected, PlainConstituent.Takes(parts is [var only] ? only : h.Built.Interner.GetOrCreateUnionType(parts), HandBuiltRefinements.Local(named(value))));

        IMistType named(string name)
        {
            return name switch
            {
                "Pos" => h.Refine(h.Int, ComparisonKind.GreaterThan, 0L, name),
                "Adult" => h.Refine(h.Int, ComparisonKind.GreaterThanOrEqual, 18L, name),
                "BigPos" => h.Refine(h.Built.Type("Int64"), ComparisonKind.GreaterThan, h.Literal(0L, h.Built.Type("Int64")), name),
                "SmallByte" => h.Refine(h.Built.Type("Byte"), ComparisonKind.LessThan, 3L, name),
                _ => h.Built.Type(name),
            };
        }
    }
}