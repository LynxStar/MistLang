using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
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

    [Fact]
    public void ASlotIsTestedBeforeTheMembersWrittenAfterIt()
    {
        var five = slots.Closed(row, slots.Literal(5));

        Assert.Equal("(row is { } __e1 && (Probe.Row<Const_5>.N is 5) && (__e1 is { First: 6 }))",
            PropertyPatternEmissionTests.Emit(Is(five, Clause(five, Slotted(Equal(5)), Member("First", Equal(6))))));
        Assert.Equal("(row is { First: 6 } __e1 && (Probe.Row<Const_5>.N is 5) && (__e1 is { Last: 7 }))",
            PropertyPatternEmissionTests.Emit(Is(five, Clause(five, Member("First", Equal(6)), Slotted(Equal(5)), Member("Last", Equal(7))))));
        Assert.Equal("(row is { First: 6 } __e1 && (Probe.Row<Const_5>.N is 5))",
            PropertyPatternEmissionTests.Emit(Is(five, Clause(five, Member("First", Equal(6)), Slotted(Equal(5))))));
    }

    [Fact]
    public void ANestedSlotIsTestedBeforeTheMembersWrittenAfterItsOwner()
    {
        var five = slots.Closed(row, slots.Literal(5));
        var holder = HandBuiltModel.Class("Holder");
        var inner = new PropertySubpattern(HandBuiltModel.Node(), "Inner", Slot(five, Equal(5)), five, new NotFoundResult());
        var negated = inner with { Pattern = new NegatedPattern(HandBuiltModel.Node(), five, Slot(five, Equal(5))) };

        Assert.Equal("(row is { Inner: { } __e1 } __e2 && (Probe.Row<Const_5>.N is 5) && (__e2 is { First: 6 }))",
            PropertyPatternEmissionTests.Emit(Is(holder, Clause(holder, inner, Member("First", Equal(6))))));
        Assert.Equal("(row is { Inner: var __e1 } __e3 && !((__e1 is { } __e2 && (Probe.Row<Const_5>.N is 5))) && (__e3 is { First: 6 }))",
            PropertyPatternEmissionTests.Emit(Is(holder, Clause(holder, negated, Member("First", Equal(6))))));
    }

    [Fact]
    public void ALaterConjunctReadsItsMembersAfterAnEarlierConjunctsSlot()
    {
        var five = slots.Closed(row, slots.Literal(5));
        var clause = new ConjunctionPattern(HandBuiltModel.Node(), five, [Slot(five, Equal(5)), Clause(five, Member("First", Equal(6)))]);
        var list = new ConjunctionPattern(HandBuiltModel.Node(), five,
            [Slot(five, Equal(5)), new ListPattern(HandBuiltModel.Node(), [new ListPatternElement(Equal(6), false, slots.Int)], five)]);

        Assert.Equal("(row is { } __e1 and { } __e2 && (Probe.Row<Const_5>.N is 5) && (__e2 is { First: 6 }))", PropertyPatternEmissionTests.Emit(Is(five, clause)));
        Assert.Equal("(row is { } __e1 and var __e2 && (Probe.Row<Const_5>.N is 5) && (__e2 is [6]))", PropertyPatternEmissionTests.Emit(Is(five, list)));
    }

    [Fact]
    public void AStructsGetterWrittenBesideASlotRunsOnTheTestedStorage()
    {
        var tick = HandBuiltSlots.Generic(HandBuiltModel.Struct("Tick<>"), "N", slots.Int);
        var next = new Property("Next", slots.Int, DeclarationFragments.Public) { DeclaringType = tick, Getter = new PropertyAccessor { Accessibility = Accessibility.Public } };
        var five = slots.Closed(tick, slots.Literal(5));
        var pattern = Clause(five, Slotted(Equal(5), tick), Member("Next", Equal(1)) with { Member = new PropertyResult(next, tick, []) });

        Assert.Equal("((Probe.Tick<Const_5>.N is 5) && (row.Next is 1))", PropertyPatternEmissionTests.Emit(Is(five, pattern)));
    }

    private ComparisonPattern Equal(long value)
    {
        return new ComparisonPattern(HandBuiltModel.Node(), slots.Int, ComparisonKind.Equal, HandBuiltModel.Literal(slots.Int, value));
    }

    private PropertyPattern Slot(ConstructedType closing, Pattern tested)
    {
        return Clause(closing, Slotted(tested));
    }

    private static PropertyPattern Clause(IMistType matched, params PropertySubpattern[] subpatterns)
    {
        return new PropertyPattern(HandBuiltModel.Node(), matched, subpatterns);
    }

    private PropertySubpattern Slotted(Pattern tested, MemberType? declaring = null)
    {
        return new PropertySubpattern(HandBuiltModel.Node(), "N", tested, slots.Int, new TypeResult((declaring ?? row).TypeParametersList[0], []));
    }

    private PropertySubpattern Member(string name, Pattern tested)
    {
        return new PropertySubpattern(HandBuiltModel.Node(), name, tested, slots.Int, new NotFoundResult());
    }

    private IsPatternExpression Is(IMistType scrutinee, Pattern pattern)
    {
        return new IsPatternExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(scrutinee, "row"), pattern, slots.Refinements.Bool);
    }
}