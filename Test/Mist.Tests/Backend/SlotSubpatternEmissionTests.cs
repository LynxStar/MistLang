using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class SlotSubpatternEmissionTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly MemberType row;

    public SlotSubpatternEmissionTests()
    {
        row = HandBuiltSlots.Generic(HandBuiltModel.Class("Row<>"), "N", slots.Int);
    }

    [Fact]
    public void AKnownClosingAnswersTheSlotBesideThePattern()
    {
        var five = slots.Closed(row, slots.Literal(5));

        Assert.Equal("(row is { } __e1 && (Probe.Row<Const_5>.N is 5))", PropertyPatternEmissionTests.Emit(Is(five, Slot(five, Equal(5)))));
    }

    [Fact]
    public void ASlotUnderNotOrOrIsTestedInsideItsOwnBranch()
    {
        var five = slots.Closed(row, slots.Literal(5));
        var either = new DisjunctionPattern(HandBuiltModel.Node(), slots.Int, [Equal(5), Equal(6)]);
        var negated = new NegatedPattern(HandBuiltModel.Node(), five, Slot(five, Equal(6)));

        Assert.Equal("(row is { } __e1 && (Probe.Row<Const_5>.N is 5 or 6))", PropertyPatternEmissionTests.Emit(Is(five, Slot(five, either))));
        Assert.Equal("(row is var __e1 && !((__e1 is { } __e2 && (Probe.Row<Const_5>.N is 6))))", PropertyPatternEmissionTests.Emit(Is(five, negated)));
    }

    [Fact]
    public void AClosingThatHoldsUnknownIsAskedThroughTheGetterDiscoveryGivesItsBase()
    {
        var some = slots.Closed(row, new UnknownValueType(slots.Int));
        var pattern = Slot(some, Equal(5));

        Assert.True(SlotBases.NeedsGetters(pattern, some));

        using var bases = SlotBases.Enter([row], [row]);
        Assert.Equal("(row is { } __e1 && (((Probe.Row\u01c01\u01c0Any)__e1).\u01c0N is 5))", PropertyPatternEmissionTests.Emit(Is(some, pattern)));
    }

    private ComparisonPattern Equal(long value)
    {
        return new ComparisonPattern(HandBuiltModel.Node(), slots.Int, ComparisonKind.Equal, HandBuiltModel.Literal(slots.Int, value));
    }

    private PropertyPattern Slot(ConstructedType closing, Pattern tested)
    {
        return new PropertyPattern(HandBuiltModel.Node(), closing,
            [new PropertySubpattern(HandBuiltModel.Node(), "N", tested, slots.Int, new TypeResult(row.TypeParametersList[0], []))]);
    }

    private IsPatternExpression Is(IMistType scrutinee, Pattern pattern)
    {
        return new IsPatternExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(scrutinee, "row"), pattern, slots.Refinements.Bool);
    }
}