// The drops a scope makes without writing them, as purity, readonly inference and context calls read
// them: a linear local's is judged exactly when some path -- a branch, a loop exit or a throw -- leaves
// its scope still owning the value, which is when the lowered release can run.

using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class ExitDropReachabilityTests
{
    private readonly LifetimeFragments f = new();

    [Fact]
    public void ARelevantExplicitDropInsideWithStillHasALexicalExitEffect()
    {
        var r = f.Local("r", f.Shared);
        var declaration = Declare(r, f.New(1, f.Shared));
        var body = HandBuiltModel.Block(declaration, With(Ref(r), HandBuiltModel.Block(Run(Drop(r)), Run(f.Call(f.Risky)))));
        var exit = Assert.Single(LocalLifetimes.Releases(new FlowGraphs(), body, member: null));

        Assert.Equal("r", exit.Name);
        Assert.Same(declaration, exit.Declaration);
    }

    [Fact]
    public void AValueHandedOnBeforeAnythingCanThrowDropsNothingAtExit()
    {
        var t = f.Local("t");

        Assert.Empty(Dropped(Declare(t, f.New(1)), Return(Ref(t))));
    }

    [Fact]
    public void ADropOnOneBranchLeavesTheOtherBranchsExitDrop()
    {
        var t = f.Local("t");
        var exit = Assert.Single(LocalLifetimes.Releases(new FlowGraphs(), HandBuiltModel.Block(Declare(t, f.New(1)), f.If(HandBuiltModel.Block(Run(Drop(t))))), member: null));

        Assert.Equal("t", exit.Name);
        Assert.Same(f.Token.MethodsList.Single(method => method.Name == "Drop"), exit.Drop);
    }

    [Fact]
    public void AThrowBeforeTheHandOffReachesTheExitDrop()
    {
        var t = f.Local("t");

        Assert.Equal(["t"], Dropped(Declare(t, f.New(1)), Run(f.Call(f.Risky)), Return(Ref(t))));
    }

    [Theory]
    [InlineData("an intrinsic comparison", false)]
    [InlineData("a logical and of a negation", false)]
    [InlineData("a comparison of enums", false)]
    [InlineData("a comparison of enums nested in a generic", false)]
    [InlineData("a pattern of a constant", false)]
    [InlineData("a pattern of a type", false)]
    [InlineData("a pattern that reads a property", true)]
    [InlineData("a declared comparison", true)]
    [InlineData("a call", true)]
    public void OnlyAConditionThatRunsCodeReachesTheExitDrop(string condition, bool reached)
    {
        var t = f.Local("t");
        var body = HandBuiltModel.Block(Declare(t, f.New(1)), new IfStatement(Condition(condition), HandBuiltModel.Block(Return(Ref(t))), null), Return(Ref(t)));

        Assert.Equal(reached ? ["t"] : [], LocalLifetimes.ReleaseEffects(new FlowGraphs(), body, member: null).Select(exit => exit.Name));
        var release = Assert.Single(LocalLifetimes.Releases(new FlowGraphs(), body, member: null));
        Assert.Equal("t", release.Name);
        Assert.Same(t, release.Holder);
        Assert.Equal(reached, release.IsReached);
    }

    [Theory]
    [InlineData("an intrinsic comparison", false)]
    [InlineData("a call", true)]
    public void OnlyAConditionThatRunsCodeReachesTheExitDropOfAParameter(string condition, bool reached)
    {
        var taken = Owned("t", f.Token);
        var pass = f.Function("Pass", HandBuiltModel.Block(new IfStatement(Condition(condition), HandBuiltModel.Block(Return(Ref(taken))), null), Return(Ref(taken))), taken);

        Assert.Equal(reached ? ["t"] : [], LocalLifetimes.ReleaseEffects(new FlowGraphs(), pass.Body!, pass).Select(exit => exit.Name));
    }

    [Fact]
    public void AReturnThatLosesTheValueReachesTheExitDrop()
    {
        var t = f.Local("t");
        var body = HandBuiltModel.Block(Declare(t, f.New(1)), new IfStatement(Condition("an intrinsic comparison"), HandBuiltModel.Block(new ReturnStatement(null, null)), null), Return(Ref(t)));

        Assert.Equal(["t"], LocalLifetimes.ReleaseEffects(new FlowGraphs(), body, member: null).Select(exit => exit.Name));
    }

    [Fact]
    public void ALocalTransferDropsOnlyTheDestination()
    {
        var t = f.Local("t");
        var r = f.Local("r");

        Assert.Equal(["r"], Dropped(Declare(t, f.New(1)), Declare(r, Ref(t))));
    }

    [Fact]
    public void ALeaseIsNeverDroppedAndItsLenderIs()
    {
        var t = f.Local("t");
        var v = f.Local("v", ownership: OwnershipKind.Frozen);

        Assert.Equal(["t"], Dropped(Declare(t, f.New(1)), Declare(v, Ref(t))));
    }

    [Fact]
    public void AConsumedBindingDropsTheValueReassignedToIt()
    {
        var t = f.Local("t");

        Assert.Equal(["t"], Dropped(Declare(t, f.New(1)), Run(Drop(t)), Run(Assign(t, f.New(2)))));
    }

    [Fact]
    public void AnUninitializedBindingIsDroppedFromWhereItWasAssigned()
    {
        var r = f.Local("r");
        var assignment = Assign(r, f.New(1));
        var exit = Assert.Single(LocalLifetimes.Releases(new FlowGraphs(), HandBuiltModel.Block(Declare(r, null), Run(assignment)), member: null));

        Assert.Equal("r", exit.Name);
        Assert.Same(assignment.Node, exit.At);
    }

    [Fact]
    public void ARelevantAliasIsDroppedThroughEveryReference()
    {
        var s = f.Local("s", f.Shared);
        var alias = f.Local("alias", f.Shared);

        Assert.Equal(["s", "alias"], Dropped(Declare(s, f.New(1, f.Shared)), Declare(alias, Ref(s))));
    }

    [Fact]
    public void AParameterIsDroppedAtExitOnlyWhenAPathStillHoldsIt()
    {
        var kept = Owned("t", f.Token);
        var handed = Owned("t", f.Token);
        var lent = Owned("t", f.Token, OwnershipKind.Frozen);
        var dropping = f.Function("Use", HandBuiltModel.Block(f.If(HandBuiltModel.Block(Run(DropOf(Ref(kept)))))), kept);
        var passing = f.Function("Pass", HandBuiltModel.Block(Run(f.Call(f.Take, Ref(handed)))), handed);
        var looking = f.Function("Look", HandBuiltModel.Block(Run(f.Call(f.Risky))), lent);

        Assert.Equal(["t"], LocalLifetimes.Releases(new FlowGraphs(), dropping.Body!, dropping).Select(exit => exit.Name));
        Assert.Empty(LocalLifetimes.Releases(new FlowGraphs(), passing.Body!, passing));
        Assert.Empty(LocalLifetimes.Releases(new FlowGraphs(), looking.Body!, looking));
    }

    [Fact]
    public void ADropsFieldIsDroppedAtExitOnlyWhenAPathStillHoldsIt()
    {
        var drop = f.HolderDrop(HandBuiltModel.Block(Run(DropOf(Ref(f.First)))));

        Assert.Equal(["Second"], LocalLifetimes.Releases(new FlowGraphs(), drop.Body!, drop).Select(exit => exit.Name));
    }

    [Fact]
    public void AValueLentToAFrozenParameterIsDroppedByItsLender()
    {
        Assert.Equal(["lent t"], Dropped(Run(f.Call(f.Peek, f.New(1)))));
    }

    [Theory]
    [InlineData("optional", true)]
    [InlineData("union", true)]
    [InlineData("optional of a type that holds one", true)]
    [InlineData("optional without a drop", false)]
    public void AUnionFieldOfADroppedValueEndsTheMemberItHolds(string held, bool ends)
    {
        var inner = HolderOf("Inner", f.Optional(f.Token));
        var outer = HolderOf("Outer", held switch
        {
            "optional" => f.Optional(f.Token),
            "union" => f.TokenOrText,
            "optional of a type that holds one" => f.Optional(inner),
            _ => f.Optional(f.Text),
        });
        var made = f.Local("made", outer);
        var body = HandBuiltModel.Block(Declare(made, Made(outer)));

        Assert.Equal(ends ? [("made", f.Token.MethodsList[0])] : [], LocalLifetimes.Releases(new FlowGraphs(), body, member: null).Select(exit => (exit.Name, exit.Drop)));
    }

    [Fact]
    public void ADeclaredDropEndsItsUnionFieldsToo()
    {
        var holder = HolderOf("Outer", f.Optional(f.Token));
        var drop = new Method("Drop", f.Void, [], default) { DeclaringType = holder, Body = HandBuiltModel.Block(), DeclarationNode = HandBuiltModel.Node() };
        holder.MethodsList.Add(drop);

        Assert.Equal([("held", f.Token.MethodsList[0])], LocalLifetimes.Releases(new FlowGraphs(), drop.Body, drop).Select(exit => (exit.Name, exit.Drop)));
    }

    private Expression Condition(string condition)
    {
        var suit = HandBuiltModel.Enum("Suit", f.Int32);
        var nested = new ConstructedType(new EnumType("Kind", "Probe", null, null, null) { UnderlyingType = f.Int32, Assembly = new MistAssembly("Probe", MistAssemblyKind.Self) }, [f.Int32]);
        var size = new Property("Size", f.Int32, default) { DeclaringType = f.Int32, Getter = new PropertyAccessor() };
        var compared = Compared(isIntrinsic: condition != "a declared comparison");
        return condition switch
        {
            "a call" => new BinaryExpression(HandBuiltModel.Node(), f.Call(f.Risky), BinaryOperatorKind.Equal, One(), f.Boolean) { Operator = compared.Operator },
            "a logical and of a negation" => new BinaryExpression(
                HandBuiltModel.Node(), new UnaryExpression(HandBuiltModel.Node(), UnaryOperatorKind.LogicalNot, f.Condition(), f.Boolean), BinaryOperatorKind.LogicalAnd, compared, f.Boolean),
            "a comparison of enums" => new BinaryExpression(HandBuiltModel.Node(), HandBuiltModel.Literal(suit), BinaryOperatorKind.Equal, HandBuiltModel.Literal(suit), f.Boolean),
            "a comparison of enums nested in a generic" => new BinaryExpression(HandBuiltModel.Node(), HandBuiltModel.Literal(nested), BinaryOperatorKind.Equal, HandBuiltModel.Literal(nested), f.Boolean),
            "a pattern of a constant" => Matches(new ComparisonPattern(HandBuiltModel.Node(), f.Int32, ComparisonKind.Equal, One())),
            "a pattern of a type" => Matches(new TypeTestPattern(HandBuiltModel.Node(), f.Int32, null)),
            "a pattern that reads a property" => Matches(new PropertyPattern(HandBuiltModel.Node(), f.Int32,
                [new PropertySubpattern(HandBuiltModel.Node(), size.Name, new ComparisonPattern(HandBuiltModel.Node(), f.Int32, ComparisonKind.Equal, One()), f.Int32, new PropertyResult(size, f.Int32, []))])),
            _ => compared,
        };
    }

    private IsPatternExpression Matches(Pattern pattern)
    {
        return new IsPatternExpression(HandBuiltModel.Node(), One(), pattern, f.Boolean);
    }

    private BinaryExpression Compared(bool isIntrinsic)
    {
        var equal = new Operator(OperatorKind.EqualEqual, f.Boolean, [new Parameter("left", f.Int32), new Parameter("right", f.Int32)], new MemberModifiers { IsStatic = true, IsIntrinsic = isIntrinsic });
        return new BinaryExpression(HandBuiltModel.Node(), One(), BinaryOperatorKind.Equal, One(), f.Boolean) { Operator = equal };
    }

    private Expression One()
    {
        return HandBuiltModel.Literal(f.Int32, 1L);
    }

    private static ClassType HolderOf(string name, IMistType held)
    {
        var holder = HandBuiltModel.Class(name);
        holder.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Linear };
        holder.FieldsList.Add(new Field("held", held, OwnershipKind.Unrestricted, default) { DeclaringType = holder });
        return holder;
    }

    private static IEnumerable<string> Dropped(params Statement[] statements)
    {
        return LocalLifetimes.Releases(new FlowGraphs(), HandBuiltModel.Block(statements), member: null).Select(exit => exit.Name);
    }
}