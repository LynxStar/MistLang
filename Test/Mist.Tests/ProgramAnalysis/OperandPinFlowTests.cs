using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// An operand already evaluated for a call is pinned until the call runs (ownership-v3 Requirement 7), so a later operand
/// that writes or replaces the pinned place, directly or through a <c>ref</c> local naming it, is refused, as is a later
/// argument of a construction that moves its holder; a sibling place stays free. An accessor's receiver is pinned until
/// the accessor runs (Requirement 20.2), against an ending or a replacement of it or of a holder on its path.
/// </summary>
[Trait("Tier", "2")]
public sealed class OperandPinFlowTests
{
    private readonly OwnedSlotFragments f = new();
    private readonly Method look;
    private readonly Method num;
    private readonly Method count;
    private readonly LocalVariable r;
    private readonly Property load;
    private readonly Property power;
    private readonly Indexer slot;
    private readonly Method takeRig;
    private readonly Method lendRig;
    private readonly Method peekRig;

    public OperandPinFlowTests()
    {
        look = Static("Look", f.Int32, Tiered("e", f.Engine, OwnershipKind.Frozen), Tiered("n", f.Int32, OwnershipKind.Unrestricted));
        num = Static("Num", f.Int32, Tiered("e", f.Engine, OwnershipKind.Frozen));
        count = Static("Count", f.Int32, Tiered("n", f.Int32, OwnershipKind.Unrestricted));
        r = Local("r", f.Rig);
        load = Settable(f.Rig, "Load");
        power = Settable(f.Engine, "Power");
        slot = new Indexer(f.Int32, [Tiered("i", f.Int32, OwnershipKind.Unrestricted)], DeclarationFragments.Public)
        {
            DeclaringType = f.Rig,
            Getter = new PropertyAccessor { Body = HandBuiltModel.Block() },
            Setter = new PropertyAccessor { Body = HandBuiltModel.Block() },
        };
        f.Rig.IndexersList.Add(slot);
        takeRig = Static("TakeRig", f.Int32, Tiered("r", f.Rig, OwnershipKind.Owned));
        lendRig = Static("LendRig", f.Int32, Tiered("r", f.Rig, OwnershipKind.Borrowed));
        peekRig = Static("PeekRig", f.Int32, Tiered("r", f.Rig, OwnershipKind.Frozen));
    }

    [Theory]
    [InlineData("a property set")]
    [InlineData("an indexer set")]
    [InlineData("an indexer read")]
    [InlineData("a compound assignment")]
    public void AnAccessorsReceiverIsNotMovedByALaterOperand(string form)
    {
        var found = Flow(Declare(r, New(f.Rig)), Run(Accessing(form, Pass(takeRig, Ref(r, 37)))));

        AssertPinnedAt37(found);
        Assert.Contains(form.Contains("indexer", StringComparison.Ordinal) ? "the arguments of 'this[]'" : "the arguments of 'Load'", found[0].Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("a property set")]
    [InlineData("an indexer set")]
    [InlineData("an indexer read")]
    [InlineData("a compound assignment")]
    public void AnAccessorsReceiverIsNotReplacedByALaterOperand(string form)
    {
        var later = Pass(peekRig, new ReplaceExpression(HandBuiltModel.Node(), Ref(r, 37), New(f.Rig), f.Rig));

        AssertPinnedAt37(Flow(Declare(r, New(f.Rig)), Run(Accessing(form, later))));
    }

    [Theory]
    [InlineData("a property set")]
    [InlineData("an indexer set")]
    [InlineData("an indexer read")]
    [InlineData("a compound assignment")]
    public void AnAccessorsReceiverMayBeLentOrLeftAloneByALaterOperand(string form)
    {
        var other = Local("o", f.Rig);

        Assert.Empty(Flow(Declare(r, New(f.Rig)), Run(Accessing(form, Pass(lendRig, Ref(r))))));
        Assert.Empty(Flow(Declare(r, New(f.Rig)), Run(Accessing(form, Pass(peekRig, Ref(r))))));
        Assert.Empty(Flow(Declare(r, New(f.Rig)), Declare(other, New(f.Rig)), Run(Accessing(form, Pass(takeRig, Ref(other))))));
    }

    [Theory]
    [InlineData("a property set")]
    [InlineData("an indexer set")]
    [InlineData("an indexer read")]
    [InlineData("a compound assignment")]
    public void AnAccessorsHoldEndsWhereItRunsSoALaterStatementMayMoveTheReceiver(string form)
    {
        Assert.Empty(Flow(Declare(r, New(f.Rig)), Run(Accessing(form, HandBuiltModel.Literal(f.Int32, 1))), Run(Pass(takeRig, Ref(r)))));
    }

    [Fact]
    public void AHolderOnAnAccessorsPathIsEndedByAMoveOrByACallThatWritesTheHeldField()
    {
        var swap = f.Body(f.Rig, "Swap", ThisTier.Borrowed, Run(Assign(Access(This(f.Rig), f.First), New(f.Engine))));
        var touch = f.Body(f.Rig, "Touch", ThisTier.Borrowed, Run(Assign(Access(This(f.Rig), f.Second), New(f.Engine))));

        AssertPinnedAt37(Flow(Declare(r, New(f.Rig)), Run(Assign(Set(Access(Ref(r), f.First), power), Pass(takeRig, Ref(r, 37))))));
        AssertPinnedAt37(Flow(Declare(r, New(f.Rig)), Run(Assign(Set(Access(Ref(r), f.First), power), CallOn(Ref(r, 37), swap)))));
        Assert.Empty(Flow(Declare(r, New(f.Rig)), Run(Assign(Set(Access(Ref(r), f.First), power), CallOn(Ref(r), touch)))));
        Assert.Empty(Flow(Declare(r, New(f.Rig)), Run(Assign(Set(Access(Ref(r), f.First), power), Pass(lendRig, Ref(r))))));
    }

    [Fact]
    public void AnAccessorsReceiverIsHeldThroughARefLocalThatNamesIt()
    {
        var alias = new LocalVariable("a", f.Rig) { IsRef = true };

        var found = Flow(Declare(r, New(f.Rig)), Declare(alias, Ref(r)), Run(Assign(Set(Ref(alias), load), Pass(takeRig, Ref(r, 37)))));

        Assert.Contains(found, diagnostic => diagnostic.Number.Value == "MIST0579" && Assert.IsType<SourceRange>(diagnostic.Location).Offset == 37);
    }

    [Fact]
    public void AnOrdinaryReceiverIsNotHeld()
    {
        var size = Settable(f.Counter, "Size");
        var k = Local("k", f.Counter);

        Assert.Empty(Flow(Declare(k, New(f.Counter)), Run(Assign(Set(Ref(k), size), Pass(count, Access(Assign(Ref(k), New(f.Counter)), f.Count))))));
    }

    [Fact]
    public void AValueTypedReceiverIsEndedOnlyByAMove()
    {
        var cell = HandBuiltModel.Struct("Cell");
        cell.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Linear, Accessibility = Accessibility.Public };
        var level = Settable(cell, "Level");
        var c = Local("c", cell);
        var takeCell = Static("TakeCell", f.Int32, Tiered("c", cell, OwnershipKind.Owned));
        var peekCell = Static("PeekCell", f.Int32, Tiered("c", cell, OwnershipKind.Frozen));

        AssertPinnedAt37(Flow(Declare(c, New(cell)), Run(Assign(Set(Ref(c), level), Pass(takeCell, Ref(c, 37))))));
        Assert.Empty(Flow(Declare(c, New(cell)), Run(Assign(Set(Ref(c), level), Pass(peekCell, new ReplaceExpression(HandBuiltModel.Node(), Ref(c), New(cell), cell))))));
    }

    [Theory]
    [InlineData("an owned tuple element")]
    [InlineData("an initializer entry")]
    [InlineData("a moving pattern")]
    public void AnAccessorsReceiverIsNotMovedByALaterOperandInAnyOwningPosition(string position)
    {
        var e = Local("e", f.Engine, OwnershipKind.Owned);

        AssertPinnedAt37(Flow(Declare(e, New(f.Engine)), Run(Assign(Set(Ref(e), power), Owning(position, Ref(e, 37))))));
    }

    [Theory]
    [InlineData("an owned tuple element")]
    [InlineData("an initializer entry")]
    [InlineData("a moving pattern")]
    public void AnAccessorsReceiverIsFreeWhenAnOwningPositionTakesAnotherValueOrAPatternOnlyLends(string position)
    {
        var e = Local("e", f.Engine, OwnershipKind.Owned);
        var other = Local("o", f.Engine, OwnershipKind.Owned);

        Assert.Empty(Flow(Declare(e, New(f.Engine)), Declare(other, New(f.Engine)), Run(Assign(Set(Ref(e), power), Owning(position, Ref(other))))));
        Assert.Empty(Flow(Declare(e, New(f.Engine)), Run(Assign(Set(Ref(e), power), Choice(Ref(e), moves: false)))));
    }

    [Fact]
    public void AHolderOnAnAccessorsPathIsFreeWhenACallWritesOnlyBelowTheHeldField()
    {
        var below = f.Body(f.Rig, "Below", ThisTier.Borrowed, Run(Assign(Access(Access(This(f.Rig), f.First), f.Rpm), HandBuiltModel.Literal(f.Int32, 3))));
        var lent = f.Body(f.Rig, "Lent", ThisTier.Borrowed, Run(CallOn(Access(This(f.Rig), f.First), f.Rev)));

        Assert.Empty(Flow(Declare(r, New(f.Rig)), Run(Assign(Set(Access(Ref(r), f.First), power), CallOn(Ref(r), below)))));
        Assert.Empty(Flow(Declare(r, New(f.Rig)), Run(Assign(Set(Access(Ref(r), f.First), power), CallOn(Ref(r), lent)))));
    }

    [Fact]
    public void ACoalescingIndexersReceiverIsHeldUntilItsGetterRunsAndFreeAfterTheStatement()
    {
        AssertPinnedAt37(Flow(Declare(r, New(f.Rig)), Run(Filling(Indexed(Ref(r), Pass(takeRig, Ref(r, 37))), HandBuiltModel.Literal(f.Int32, 1)))));
        Assert.Empty(Flow(Declare(r, New(f.Rig)), Run(Filling(Indexed(Ref(r), HandBuiltModel.Literal(f.Int32, 0)), HandBuiltModel.Literal(f.Int32, 1))), Run(Pass(takeRig, Ref(r)))));
    }

    private Expression Owning(string position, Expression value)
    {
        var pair = Tuple(f.Engine, f.Int32);
        return position switch
        {
            "an owned tuple element" => Pass(Static("TakePair", f.Int32, Tiered("p", pair, OwnershipKind.Owned)), Literal(pair, value, HandBuiltModel.Literal(f.Int32, 1))),
            "an initializer entry" => Pass(
                Static("TakePass", f.Int32, Tiered("p", f.Pass, OwnershipKind.Owned)),
                new NewExpression(HandBuiltModel.Node(), f.Pass, [], null, [new ObjectInitializerAssignment(HandBuiltModel.Node(), "Held", value, f.Engine, member: new FieldResult(f.Held, f.Pass, []))], null)),
            _ => Choice(value, moves: true),
        };
    }

    private SwitchExpression Choice(Expression scrutinee, bool moves)
    {
        var m = Local("m", f.Engine, moves ? OwnershipKind.Owned : OwnershipKind.Unrestricted);
        var result = moves ? Pass(Static("TakeEngine", f.Int32, Tiered("e", f.Engine, OwnershipKind.Owned)), Ref(m)) : Pass(count, Access(Ref(m), f.Rpm));
        var arm = new SwitchArm(HandBuiltModel.Node(), new TypeTestPattern(HandBuiltModel.Node(), f.Engine, m) { MovesScrutinee = moves }, null, result);
        return new SwitchExpression(HandBuiltModel.Node(), scrutinee, [arm], f.Int32);
    }

    private AssignmentExpression Filling(Expression target, Expression value)
    {
        return new AssignmentExpression(HandBuiltModel.Node(), target, value, f.Int32, isCoalescing: true);
    }

    private Expression Accessing(string form, Expression later)
    {
        return form switch
        {
            "a property set" => Assign(Set(Ref(r), load), later),
            "an indexer set" => Assign(Indexed(Ref(r), HandBuiltModel.Literal(f.Int32, 0)), later),
            "an indexer read" => Pass(Static("Use", f.Int32, Tiered("n", f.Int32, OwnershipKind.Unrestricted)), Indexed(Ref(r), later)),
            _ => new CompoundAssignmentExpression(HandBuiltModel.Node(), Set(Ref(r), load), BinaryOperatorKind.Add, later, f.Int32, null, IncrementForm.None),
        };
    }

    private IndexExpression Indexed(Expression receiver, Expression index)
    {
        return new IndexExpression(HandBuiltModel.Node(), receiver, index, f.Int32) { Indexer = slot };
    }

    private static MemberAccessExpression Set(Expression receiver, Property property)
    {
        return new MemberAccessExpression(HandBuiltModel.Node(), receiver, property.Name, property.Type, member: new PropertyResult(property, receiver.Type, []));
    }

    private Property Settable(ProgramModel.Model.Types.ConcreteType holder, string name)
    {
        var property = new Property(name, f.Int32, DeclarationFragments.Public)
        {
            DeclaringType = holder,
            Getter = new PropertyAccessor { Body = HandBuiltModel.Block() },
            Setter = new PropertyAccessor { Body = HandBuiltModel.Block() },
        };
        holder.PropertiesList.Add(property);
        return property;
    }

    [Theory]
    [InlineData("replaced")]
    [InlineData("assigned")]
    public void APinnedPlaceIsNotWrittenByALaterArgument(string write)
    {
        var slot = Access(Ref(r), f.First, 37);
        Expression later = write == "replaced"
            ? Pass(num, new ReplaceExpression(HandBuiltModel.Node(), slot, New(f.Engine), f.Engine))
            : Pass(count, Access(Assign(slot, New(f.Engine)), f.Rpm));

        AssertPinnedAt37(Flow(Declare(r, New(f.Rig)), Run(Pass(look, Access(Ref(r), f.First), later))));
    }

    [Fact]
    public void ASiblingOfAPinnedPlaceIsFreeToBeReplaced()
    {
        var later = Pass(num, new ReplaceExpression(HandBuiltModel.Node(), Access(Ref(r), f.Second), New(f.Engine), f.Engine));

        Assert.Empty(Flow(Declare(r, New(f.Rig)), Run(Pass(look, Access(Ref(r), f.First), later))));
    }

    [Fact]
    public void APinnedPlaceIsNotReplacedThroughARefLocalThatNamesIt()
    {
        var alias = new LocalVariable("a", f.Engine) { IsRef = true };
        var later = Pass(num, new ReplaceExpression(HandBuiltModel.Node(), Ref(alias, 37), New(f.Engine), f.Engine));

        AssertPinnedAt37(Flow(Declare(r, New(f.Rig)), Declare(alias, Access(Ref(r), f.First)), Run(Pass(look, Access(Ref(r), f.First), later))));
    }

    [Fact]
    public void AConstructionsOperandIsPinnedLikeACallsOperand()
    {
        var pair = Class("Pair", default);
        var constructor = new Constructor("Pair", pair, [Tiered("e", f.Engine, OwnershipKind.Frozen), Tiered("n", f.Int32, OwnershipKind.Unrestricted)], DeclarationFragments.Public)
        {
            DeclaringType = pair,
        };
        var takeRig = Static("TakeRig", f.Int32, Tiered("r", f.Rig, OwnershipKind.Owned));
        var creation = new NewExpression(HandBuiltModel.Node(), pair, [Access(Ref(r), f.First), Pass(takeRig, Ref(r, 37))], constructor, [], [f.Engine, f.Int32]);

        AssertPinnedAt37(Flow(Declare(r, New(f.Rig)), Run(creation)));
    }

    [Fact]
    public void EveryLaterActThatChangesAPinnedOperandIsRefused()
    {
        var x = Local("x", f.Engine, OwnershipKind.Owned);
        var y = Local("y", f.Engine, OwnershipKind.Owned);
        var pair = Static("Pair", f.Int32, Tiered("a", f.Engine, OwnershipKind.Frozen), Tiered("b", f.Engine, OwnershipKind.Frozen), Tiered("n", f.Int32, OwnershipKind.Unrestricted));
        var both = Static("Both", f.Int32, Tiered("a", f.Engine, OwnershipKind.Owned), Tiered("b", f.Engine, OwnershipKind.Owned));

        var found = Flow(Declare(x, New(f.Engine)), Declare(y, New(f.Engine)), Run(Pass(pair, Ref(x), Ref(y), Pass(both, Ref(x, 37), Ref(y, 38)))));

        Assert.Equal([("MIST0579", 37), ("MIST0579", 38)], found.Select(diagnostic => (diagnostic.Number.Value, Assert.IsType<SourceRange>(diagnostic.Location).Offset)));
    }

    private static void AssertPinnedAt37(IReadOnlyList<Diagnostic> found)
    {
        var pinned = Assert.Single(found);
        Assert.Equal("MIST0579", pinned.Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(pinned.Location).Offset);
    }

    private IReadOnlyList<Diagnostic> Flow(params Statement[] statements)
    {
        return f.Model.Analyze(new OwnershipAnalyzer(), HandBuiltModel.Block(statements));
    }

    private static Parameter Tiered(string name, IMistType type, OwnershipKind ownership)
    {
        return new Parameter(name, type, new ParameterModifier(false, false, ownership)) { DeclarationNode = DeclarationFragments.At<ParameterNode>(41) };
    }

    private static InvocationExpression Pass(Method method, params Expression[] arguments)
    {
        return new InvocationExpression(
            HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), method), arguments, method.ReturnType, method,
            [.. method.ParametersList.Select(parameter => parameter.Type)]);
    }
}