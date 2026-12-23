using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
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
        var tick = Ticking(out var next);
        var five = slots.Closed(tick, slots.Literal(5));
        var pattern = Clause(five, Slotted(Equal(5), tick), next);

        Assert.Equal("((Probe.Tick<Const_5>.N is 5) && (row.Next is 1))", PropertyPatternEmissionTests.Emit(Is(five, pattern)));
    }

    [Fact]
    public void AStructBehindATypeTestIsTestedOnTheNarrowedValue()
    {
        var tick = Ticking(out var next);
        var five = slots.Closed(tick, slots.Literal(5));
        var other = HandBuiltModel.Class("Other");
        var clause = Clause(five, Slotted(Equal(5), tick), next);
        var union = new UnionType([five, other]);
        var tested = new TypeTestPattern(HandBuiltModel.Node(), five, null, five) { UnionInput = union };

        Assert.Equal("(row is Probe.Tick<Const_5> and { } __e1 && ((Probe.Tick<Const_5>.N is 5) && (__e1.Next is 1)))",
            PropertyPatternEmissionTests.Emit(Is(slots.Refinements.Built.Type("Object"), Both(five, Test(five), clause))));
        Assert.Equal("(row is { AsTick_1_Const_5OrNull: Probe.Tick<Const_5> and { } __e1 } && ((Probe.Tick<Const_5>.N is 5) && (__e1.Next is 1)))",
            PropertyPatternEmissionTests.Emit(Is(union, new ConjunctionPattern(HandBuiltModel.Node(), five, [tested, clause]) { UnionInput = union })));
    }

    [Fact]
    public void ConjunctsAfterATypeTestShareOneStructValue()
    {
        var tick = Ticking(out var next);
        var five = slots.Closed(tick, slots.Literal(5));
        var pattern = Both(five, Test(five), Clause(five, Slotted(Equal(5), tick), next), Clause(five, Member("Hits", Equal(1))));

        Assert.Equal("(row is Probe.Tick<Const_5> and { } __e1 && (((Probe.Tick<Const_5>.N is 5) && (__e1.Next is 1)) && (__e1 is { Hits: 1 })))",
            PropertyPatternEmissionTests.Emit(Is(slots.Refinements.Built.Type("Object"), pattern)));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void ConjunctsAfterARefinedTypeTestShareTheStructItsGetterWrites(bool writes, bool throughACall)
    {
        var tick = Ticking(out var next);
        next = throughACall ? CallingNext(tick) : next;
        var five = slots.Closed(tick, slots.Literal(5));
        var count = Member("Count", Equal(0));
        var refined = new TypeTestPattern(HandBuiltModel.Node(), HandBuiltModel.Refined(five, "Fresh"), null, refinement: Clause(five, count));
        next = writes ? next : count;
        var pattern = Both(five, refined, Clause(five, Slotted(Equal(5), tick), next), Clause(five, Member("Hits", Equal(1))));

        Assert.Equal(writes
                ? "(row is Probe.Tick<Const_5> and { } __e1 && ((__e1 is { Count: 0 }) && ((Probe.Tick<Const_5>.N is 5) && (__e1.Next is 1)) && (__e1 is { Hits: 1 })))"
                : "(row is Probe.Tick<Const_5> and { Count: 0 } and { } __e1 and { } __e2 && (Probe.Tick<Const_5>.N is 5) && (__e1 is { Count: 0 }) && (__e2 is { Hits: 1 }))",
            PropertyPatternEmissionTests.Emit(Is(slots.Refinements.Built.Type("Object"), pattern)));
    }

    [Fact]
    public void AStructFieldIsTestedOnACopy()
    {
        var tick = Ticking(out var next);
        var five = slots.Closed(tick, slots.Literal(5));
        var field = new Field("Held", five, OwnershipKind.Unrestricted, DeclarationFragments.Public) { DeclaringType = HandBuiltModel.Class("Box") };
        var test = new IsPatternExpression(HandBuiltModel.Node(), new FieldReferenceExpression(HandBuiltModel.Node(), field),
            Clause(five, Slotted(Equal(5), tick), next), slots.Refinements.Bool);

        Assert.Equal("(this.Held is var __e1 && ((Probe.Tick<Const_5>.N is 5) && (__e1.Next is 1)))", PropertyPatternEmissionTests.Emit(test));
    }

    [Fact]
    public void ATypeTestUnderNotOrOrNarrowsTheMembersBesideASlot()
    {
        var five = slots.Closed(row, slots.Literal(5));
        var matched = slots.Refinements.Built.Type("Object");
        var narrowed = Both(five, Test(five), Clause(five, Slotted(Equal(5)), Member("First", Equal(6))));
        var negated = new NegatedPattern(HandBuiltModel.Node(), matched, narrowed);
        var either = new DisjunctionPattern(HandBuiltModel.Node(), matched, [narrowed, Test(HandBuiltModel.Class("Other"))]);

        Assert.Equal("(row is var __e1 && !((__e1 is Probe.Row<Const_5> and { } __e2 && (Probe.Row<Const_5>.N is 5) && (__e2 is { First: 6 }))))",
            PropertyPatternEmissionTests.Emit(Is(matched, negated)));
        Assert.Equal("(row is var __e1 && ((__e1 is Probe.Row<Const_5> and { } __e2 && (Probe.Row<Const_5>.N is 5) && (__e2 is { First: 6 })) || (__e1 is Other)))",
            PropertyPatternEmissionTests.Emit(Is(matched, either)));
    }

    private MemberType Ticking(out PropertySubpattern next)
    {
        var tick = HandBuiltSlots.Generic(HandBuiltModel.Struct("Tick<>"), "N", slots.Int);
        var getter = new Property("Next", slots.Int, DeclarationFragments.Public) { DeclaringType = tick, Getter = new PropertyAccessor { Accessibility = Accessibility.Public } };
        next = Member("Next", Equal(1)) with { Member = new PropertyResult(getter, tick, []) };
        return tick;
    }

    private PropertySubpattern CallingNext(MemberType tick)
    {
        var node = HandBuiltModel.Node();
        var hits = new Field("Hits", slots.Int, default, DeclarationFragments.Public) { DeclaringType = tick };
        var write = new AssignmentExpression(node, new FieldReferenceExpression(node, hits), HandBuiltModel.Literal(slots.Int, 1), slots.Int);
        var up = new Method("Up", slots.Int, [], DeclarationFragments.Public) { DeclaringType = tick, Body = HandBuiltModel.Block(new ReturnStatement(write, slots.Int)) };
        var call = new InvocationExpression(node, new MethodReferenceExpression(node, up), [], slots.Int, up, []);
        var getter = new Property("Next", slots.Int, DeclarationFragments.Public) { DeclaringType = tick, Getter = new PropertyAccessor { ExpressionBody = call } };
        return Member("Next", Equal(1)) with { Member = new PropertyResult(getter, tick, []) };
    }

    private static TypeTestPattern Test(IMistType tested)
    {
        return new TypeTestPattern(HandBuiltModel.Node(), tested, null);
    }

    private static ConjunctionPattern Both(IMistType narrowed, params Pattern[] operands)
    {
        return new ConjunctionPattern(HandBuiltModel.Node(), narrowed, operands);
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