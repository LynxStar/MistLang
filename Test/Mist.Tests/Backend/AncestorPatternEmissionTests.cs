using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

/// <summary>
/// A test against a struct the value's own struct inherits emits the value held at its own type and a converted copy tested
/// beside the pattern (struct-inheritance Requirement 4).
/// </summary>
[Trait("Tier", "2")]
public sealed class AncestorPatternEmissionTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly StructType root = HandBuiltModel.Struct("Root");
    private readonly StructType leaf = HandBuiltModel.Struct("Leaf");

    public AncestorPatternEmissionTests()
    {
        var middle = HandBuiltModel.Struct("Middle");
        middle.BaseType = root;
        leaf.BaseType = middle;
    }

    private IsPatternExpression Is(IMistType scrutinee, Pattern pattern)
    {
        return new IsPatternExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(scrutinee, "k"), pattern, slots.Refinements.Bool);
    }

    [Fact]
    public void ATestThatBindsTestsTheConvertedCopyAndOneThatBindsNothingOnlyTheValuesPresence()
    {
        var bound = new TypeTestPattern(HandBuiltModel.Node(), root, new LocalVariable("b", root));

        Assert.Equal("(k is { } __e1 && (((Root)__e1) is Root b))", PropertyPatternEmissionTests.Emit(Is(leaf, bound)));
        Assert.Equal("k is { }", PropertyPatternEmissionTests.Emit(Is(leaf, new TypeTestPattern(HandBuiltModel.Node(), root, null))));
    }

    [Fact]
    public void ASwitchArmTestsTheConvertedCopyInItsGuard()
    {
        var arm = new SwitchArm(HandBuiltModel.Node(), new TypeTestPattern(HandBuiltModel.Node(), root, new LocalVariable("b", root)), null, HandBuiltModel.Literal(slots.Int, 1));
        var switched = new SwitchExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(leaf, "k"), [arm], slots.Int);

        Assert.Equal("k switch { { } __e1 when (((Root)__e1) is Root b) => 1 }", PropertyPatternEmissionTests.Emit(switched));
    }

    [Fact]
    public void ASwitchOfARefStructThrowsForItselfSinceCSharpWouldBoxTheUnmatchedValue()
    {
        leaf.Modifiers = new MemberModifiers { IsRef = true };
        var arms = new[]
        {
            new SwitchArm(HandBuiltModel.Node(), new TypeTestPattern(HandBuiltModel.Node(), root, new LocalVariable("b", root)), HandBuiltModel.Literal(slots.Refinements.Bool, true), HandBuiltModel.Literal(slots.Int, 1)),
            new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), leaf, null), null, HandBuiltModel.Literal(slots.Int, 2)),
        };

        Assert.Equal("k switch { { } __e1 when (((Root)__e1) is Root b) && true => 1, var _ when true is var _ => 2, _ => throw new System.Runtime.CompilerServices.SwitchExpressionException() }",
            PropertyPatternEmissionTests.Emit(new SwitchExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(leaf, "k"), arms, slots.Int)));
    }

    [Fact]
    public void ATupleHoldsARefStructAsTheBaseItsSlotNames()
    {
        leaf.Modifiers = new MemberModifiers { IsRef = true };
        var tuple = new TupleLiteralExpression(HandBuiltModel.Node(), [HandBuiltRefinements.Local(leaf, "k"), HandBuiltModel.Literal(slots.Int, 1)], [null, null], new TupleType([root, slots.Int]));

        Assert.Equal("(((Root)k), 1)", PropertyPatternEmissionTests.Emit(tuple));
    }

    [Fact]
    public void ASwitchArmThatBindsNothingStillTestsTheCopySoTheArmsAfterItStayReachable()
    {
        var arms = new[]
        {
            new SwitchArm(HandBuiltModel.Node(), new TypeTestPattern(HandBuiltModel.Node(), root, null), null, HandBuiltModel.Literal(slots.Int, 1)),
            new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), leaf, null), null, HandBuiltModel.Literal(slots.Int, 2)),
        };
        var switched = new SwitchExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(leaf, "k"), arms, slots.Int);
        var tuple = new TuplePattern(HandBuiltModel.Node(),
            [new TypeTestPattern(HandBuiltModel.Node(), root, null), new CatchAllPattern(HandBuiltModel.Node(), slots.Int, null)],
            new TupleType([leaf, slots.Int]), null, null);
        var pair = new SwitchExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(new TupleType([leaf, slots.Int]), "t"),
            [new SwitchArm(HandBuiltModel.Node(), tuple, null, HandBuiltModel.Literal(slots.Int, 1))], slots.Int);

        Assert.Equal("k switch { { } __e1 when (((Root)__e1) is Root) => 1, var _ => 2 }", PropertyPatternEmissionTests.Emit(switched));
        Assert.Equal("t switch { ({ } __e1, var _) when (((Root)__e1) is Root) => 1 }", PropertyPatternEmissionTests.Emit(pair));
    }

    [Fact]
    public void EveryConjunctAfterTheTestAndAPropertyPatternHeadedByItTestTheConvertedCopy()
    {
        var conjunction = new ConjunctionPattern(HandBuiltModel.Node(), root,
            [new TypeTestPattern(HandBuiltModel.Node(), root, null), new CatchAllPattern(HandBuiltModel.Node(), root, new LocalVariable("x", root))]);
        var property = new PropertyPattern(HandBuiltModel.Node(), root,
            [new PropertySubpattern(HandBuiltModel.Node(), "Id", new ComparisonPattern(HandBuiltModel.Node(), slots.Int, ComparisonKind.Equal, HandBuiltModel.Literal(slots.Int, 0)), slots.Int, new NotFoundResult())],
            null, new TypeTestPattern(HandBuiltModel.Node(), root, null));

        Assert.Equal("(k is { } __e1 && (((Root)__e1) is Root and var x))", PropertyPatternEmissionTests.Emit(Is(leaf, conjunction)));
        Assert.Equal("(k is { } __e1 && (((Root)__e1) is Root { Id: 0 }))", PropertyPatternEmissionTests.Emit(Is(leaf, property)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void APropertyConjunctTestsTheConvertedCopyInsideABooleanBranch(bool negated)
    {
        var comparison = new ComparisonPattern(HandBuiltModel.Node(), slots.Int, ComparisonKind.Equal, HandBuiltModel.Literal(slots.Int, 0));
        var member = new PropertySubpattern(HandBuiltModel.Node(), "Id", comparison, slots.Int, new NotFoundResult());
        var conjunction = new ConjunctionPattern(HandBuiltModel.Node(), leaf,
            [new TypeTestPattern(HandBuiltModel.Node(), root, null), new PropertyPattern(HandBuiltModel.Node(), leaf, [member])]);
        Pattern branch = negated
            ? new NegatedPattern(HandBuiltModel.Node(), leaf, conjunction)
            : new DisjunctionPattern(HandBuiltModel.Node(), leaf, [conjunction, new CatchAllPattern(HandBuiltModel.Node(), leaf, null)]);

        Assert.Contains("is Root and { Id: 0 }", PropertyPatternEmissionTests.Emit(Is(leaf, branch)));
    }

    [Fact]
    public void ATuplesElementIsTestedAtTheElementsOwnStruct()
    {
        var pair = new TupleType([leaf, slots.Int]);
        var tuple = new TuplePattern(HandBuiltModel.Node(),
            [new TypeTestPattern(HandBuiltModel.Node(), root, new LocalVariable("b", root)), new CatchAllPattern(HandBuiltModel.Node(), slots.Int, null)],
            pair, null, null);

        Assert.Equal("(k is ({ } __e1, var _) && (((Root)__e1) is Root b))", PropertyPatternEmissionTests.Emit(Is(pair, tuple)));
    }

    [Fact]
    public void AClosingHoldingUnknownIsConvertedAsItEntersItsAncestorsBaseAndTheTestedClosingCheckedThereBoundOrNot()
    {
        var tag = (StructType)HandBuiltSlots.Generic(HandBuiltModel.Struct("Tag<>"), "N", slots.Int);
        var sub = (StructType)HandBuiltSlots.Generic(HandBuiltModel.Struct("Sub<>"), "M", slots.Int);
        sub.BaseType = slots.Closed(tag, sub.TypeParametersList[0]);

        foreach(var type in new MemberType[] { tag, sub })
        {
            type.Modifiers = new MemberModifiers { Accessibility = Accessibility.Public };
            TypeParameterDomainResolver.ProjectValues(type);
        }

        using var routes = SlotRoutes.Enter(SlotRoutes.Discover([], [], [tag, sub]));
        using var bases = SlotBases.Enter([tag, sub], []);
        var four = slots.Closed(tag, slots.Literal(4));

        Assert.Equal("(k.ǀCopy is { } __e1 && (((Probe.Tagǀ1ǀAny)((Probe.Subǀ1ǀAny)(object)__e1).ǀTo_ProbeǀTagǀ1) is Probe.Tag<Const_4> b))",
            PropertyPatternEmissionTests.Emit(Is(slots.Closed(sub, UnknownType.Instance), new TypeTestPattern(HandBuiltModel.Node(), four, new LocalVariable("b", four)))));
        Assert.Equal("(k.ǀCopy is { } __e1 && (((Probe.Tagǀ1ǀAny)((Probe.Subǀ1ǀAny)(object)__e1).ǀTo_ProbeǀTagǀ1) is Probe.Tag<Const_4>))",
            PropertyPatternEmissionTests.Emit(Is(slots.Closed(sub, UnknownType.Instance), new TypeTestPattern(HandBuiltModel.Node(), four, null))));
    }
}