using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Semantics;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class UnknownEnclosingClosureDecisionTests
{
    [Theory]
    [InlineData(true, true, "TOuter", "TInner")]
    [InlineData(true, false, "TOuter")]
    [InlineData(false, true, "TInner")]
    [InlineData(false, false)]
    public void OnlyUnknownTypeArgumentPositionsAreNamedAcrossTheEnclosingChain(
        bool outerUnknown, bool innerUnknown, params string[] expected)
    {
        var integer = UnknownViewDecisionTests.Generic("Int32", null);
        var outer = UnknownViewDecisionTests.Generic("Outer<,,>", null, "OuterConcrete", "TOuter", "OuterLength");
        outer.TypeParametersList[2].IsDependent = true;
        outer.TypeParametersList[2].Domain = integer;
        var middle = UnknownViewDecisionTests.Generic("Middle", outer);
        var inner = UnknownViewDecisionTests.Generic("Inner<,,>", middle, "InnerLength", "TInner", "InnerConcrete");
        inner.TypeParametersList[0].IsDependent = true;
        inner.TypeParametersList[0].Domain = integer;

        var enclosing = new ConstructedType(outer, [integer, outerUnknown ? UnknownType.Instance : integer, UnknownType.Instance]);
        var carrier = new ConstructedType(middle, [], enclosing);
        var closed = new ConstructedType(inner, [UnknownType.Instance, innerUnknown ? UnknownType.Instance : integer, integer], carrier);

        Assert.Equal(expected.Length == 0 ? null : "MIST0203", UnknownClosureAnalyzer.Judge(closed)?.Number.Value);
        Assert.Equal(expected.Order(StringComparer.Ordinal),
            UnknownClosureAnalyzer.UnknownPositions(closed).Items.Cast<NameValue>().Select(item => item.Name).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void ACarriedNestedEnumHasOnlyItsEnclosingOffendingPosition()
    {
        var outer = UnknownViewDecisionTests.Generic("Outer<>", null, "TOuter");
        var nested = new EnumType("Choice", "Probe", outer.Scope, outer, null);
        var enclosing = new ConstructedType(outer, [UnknownType.Instance]);
        var closed = new ConstructedType(nested, [], enclosing);

        Assert.Equal("MIST0203", UnknownClosureAnalyzer.Judge(closed)?.Number.Value);
        Assert.Equal(new NameValue("TOuter"), Assert.Single(UnknownClosureAnalyzer.UnknownPositions(closed).Items));
    }
}