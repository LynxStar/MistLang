using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class PatternHandoffPathTests
{
    private readonly LifetimeFragments f = new();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnIfHandsItsTemporaryToTheVarBindingAlone(bool consume)
    {
        var node = HandBuiltModel.Node();
        var made = f.New(1);
        var binding = f.Local("t");
        var test = new IsPatternExpression(node, made, new CatchAllPattern(node, f.Token, binding), f.Boolean);
        var argument = Ref(binding);
        var branch = new IfStatement(test, HandBuiltModel.Block(Run(f.Call(consume ? f.Take : f.Peek, argument))), null);

        var plan = LocalLifetimes.Plan(new FlowGraphs(), HandBuiltModel.Block(branch));

        var handoff = Assert.IsType<PatternHandoff>(Assert.Single(plan.Bound(branch)));
        Assert.Same(made, handoff.Holder);
        Assert.Same(binding, handoff.Site.Binding);
        Assert.Equal(LifetimeRelease.Guarded, plan.ReleaseOf(binding));
        Assert.Equal(consume ? [new LifetimeMark(binding, Owned: false)] : [], plan.MarksAfter(argument));
        Assert.Empty(LentValues.Once(new FlowGraphs(), branch));
        Assert.Empty(LentValues.HeldScrutinees(new FlowGraphs(), [branch, test]));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AWhileHandsTheSelectionToTheBindingOnlyWhenEveryArmMakesATemporary(bool mixed)
    {
        var node = HandBuiltModel.Node();
        var source = f.Local("source", f.Token, OwnershipKind.Owned);
        var binding = f.Local("t");
        var selection = new SwitchExpression(node, f.Condition(),
            [new SwitchArm(node, new CatchAllPattern(node, f.Boolean, null), f.Condition(), f.New(1)),
            new SwitchArm(node, new CatchAllPattern(node, f.Boolean, null), null, mixed ? Ref(source) : f.New(2))], f.Token);
        var test = new IsPatternExpression(node, selection, new CatchAllPattern(node, f.Token, binding), f.Boolean);
        var condition = new BinaryExpression(node, test, BinaryOperatorKind.LogicalAnd, f.Condition(), f.Boolean);
        var loop = new WhileStatement(condition, HandBuiltModel.Block(Run(f.Call(f.Peek, Ref(binding)))));

        var plan = LocalLifetimes.Plan(new FlowGraphs(), HandBuiltModel.Block(Declare(source, f.New(3)), loop));

        Assert.Empty(LentValues.Repeated(new FlowGraphs(), loop));
        if(mixed)
        {
            Assert.Empty(plan.Bound(loop));
            Assert.NotEqual(LifetimeRelease.None, plan.ReleaseOf(source));
            return;
        }

        var handoff = Assert.IsType<PatternHandoff>(Assert.Single(plan.Bound(loop)));
        Assert.Same(selection, handoff.Holder);
        Assert.Same(binding, handoff.Site.Binding);
        Assert.NotEqual(LifetimeRelease.None, plan.ReleaseOf(binding));
    }

    [Theory]
    [InlineData("if", false, "temporary")]
    [InlineData("if", false, "selection")]
    [InlineData("if", false, "local")]
    [InlineData("if", true, "temporary")]
    [InlineData("if", true, "selection")]
    [InlineData("if", true, "local")]
    [InlineData("while", false, "temporary")]
    [InlineData("while", false, "selection")]
    [InlineData("while", false, "local")]
    [InlineData("while", true, "temporary")]
    [InlineData("while", true, "selection")]
    [InlineData("while", true, "local")]
    [InlineData("for-condition", false, "temporary")]
    [InlineData("for-condition", false, "selection")]
    [InlineData("for-condition", false, "local")]
    [InlineData("for-condition", true, "temporary")]
    [InlineData("for-condition", true, "selection")]
    [InlineData("for-condition", true, "local")]
    [InlineData("for-step", false, "temporary")]
    [InlineData("for-step", false, "selection")]
    [InlineData("for-step", false, "local")]
    [InlineData("for-step", true, "temporary")]
    [InlineData("for-step", true, "selection")]
    [InlineData("for-step", true, "local")]
    public void AnArmInsideAConditionOwnsTheTemporaryItsTestNames(string host, bool inGuard, string source)
    {
        var node = HandBuiltModel.Node();
        var place = f.Local("place", f.Token, OwnershipKind.Owned);
        var binding = f.Local("t");
        Expression scrutinee = source switch
        {
            "temporary" => f.New(1),
            "selection" => new SwitchExpression(node, f.Condition(),
                [new SwitchArm(node, new CatchAllPattern(node, f.Boolean, null), f.Condition(), f.New(1)),
                new SwitchArm(node, new CatchAllPattern(node, f.Boolean, null), null, f.New(2))], f.Token),
            _ => Ref(place),
        };
        var test = new IsPatternExpression(node, scrutinee, new CatchAllPattern(node, f.Token, binding), f.Boolean);
        var arm = new SwitchArm(node, new CatchAllPattern(node, f.Boolean, null), inGuard ? test : null, inGuard ? f.Condition() : test);
        var skipped = new SwitchArm(node, new CatchAllPattern(node, f.Boolean, null), null, f.Condition());
        var condition = new SwitchExpression(node, f.Condition(), [arm, skipped], f.Boolean);
        Statement statement = host switch
        {
            "if" => new IfStatement(condition, HandBuiltModel.Block(), null),
            "while" => new WhileStatement(condition, HandBuiltModel.Block()),
            "for-condition" => new ForStatement(null, condition, null, HandBuiltModel.Block()),
            _ => new ForStatement(null, f.Condition(), condition, HandBuiltModel.Block()),
        };

        var plan = LocalLifetimes.Plan(new FlowGraphs(), HandBuiltModel.Block(Declare(place, f.New(3)), statement));

        Assert.Empty(plan.Bound(statement));
        Assert.Empty(plan.Bound(skipped));
        Assert.Empty(LentValues.Once(new FlowGraphs(), statement).Concat(LentValues.Repeated(new FlowGraphs(), statement)));
        Assert.Empty(LentValues.HeldScrutinees(new FlowGraphs(), [statement, arm, test]));
        if(source == "local")
        {
            Assert.Empty(plan.Bound(arm));
            Assert.NotEqual(LifetimeRelease.None, plan.ReleaseOf(place));
            return;
        }

        var handoff = Assert.IsType<PatternHandoff>(Assert.Single(plan.Bound(arm)));
        Assert.Same(scrutinee, handoff.Holder);
        Assert.Same(binding, handoff.Site.Binding);
        Assert.NotEqual(LifetimeRelease.None, plan.ReleaseOf(binding));
    }

    [Fact]
    public void AConditionTakesTheTemporaryAGuardNamesAndItsArmYields()
    {
        var node = HandBuiltModel.Node();
        var named = f.Local("t");
        var made = f.New(1);
        var guard = new IsPatternExpression(node, made, new CatchAllPattern(node, f.Token, named), f.Boolean);
        var yielded = Ref(named);
        var arm = new SwitchArm(node, new CatchAllPattern(node, f.Boolean, null), guard, yielded);
        var other = new SwitchArm(node, new CatchAllPattern(node, f.Boolean, null), null, f.New(2));
        var selection = new SwitchExpression(node, f.Condition(), [arm, other], f.Token);
        var binding = f.Local("r");
        var branch = new IfStatement(new IsPatternExpression(node, selection, new CatchAllPattern(node, f.Token, binding), f.Boolean), HandBuiltModel.Block(), null);

        var plan = LocalLifetimes.Plan(new FlowGraphs(), HandBuiltModel.Block(branch));

        Assert.Same(made, Assert.IsType<PatternHandoff>(Assert.Single(plan.Bound(arm))).Holder);
        var handoff = Assert.IsType<PatternHandoff>(Assert.Single(plan.Bound(branch)));
        Assert.Same(selection, handoff.Holder);
        Assert.Same(binding, handoff.Site.Binding);
        Assert.Contains(new LifetimeMark(named, Owned: false), plan.MarksAfter(yielded));
        Assert.Empty(LentValues.Once(new FlowGraphs(), branch));
    }

    [Fact]
    public void ALaterArmCanPassItsTemporaryBindingToAnOwningCall()
    {
        f.Holder.MethodsList.Add(new Method("Drop", f.Void, [], default) { DeclaringType = f.Holder });
        var make = new Method("MakeUnion", new UnionType([f.Holder, f.Token]), [], new MemberModifiers { IsStatic = true, IsOwned = true });
        var take = new Method("Take", f.Int32, [new Parameter("token", f.Token)], new MemberModifiers { IsStatic = true });
        var scrutinee = f.Call(make);
        var moved = f.Local("moved", f.Holder, OwnershipKind.Owned);
        var binding = f.Local("binding", f.Token);
        var first = new SwitchArm(HandBuiltModel.Node(), MovingPattern(moved), null, HandBuiltModel.Literal(f.Int32, 1));
        var second = new SwitchArm(HandBuiltModel.Node(), new TypeTestPattern(HandBuiltModel.Node(), f.Token, binding), null, f.Call(take, Ref(binding)));
        var choice = new SwitchExpression(HandBuiltModel.Node(), scrutinee, [first, second], f.Int32);
        var declaration = Declare(f.Local("n", f.Int32), choice);

        var plan = LocalLifetimes.Plan(new FlowGraphs(), HandBuiltModel.Block(declaration));

        Assert.Same(scrutinee, Assert.IsType<PatternHandoff>(Assert.Single(plan.Bound(first))).Holder);
        Assert.Same(scrutinee, Assert.IsType<PatternHandoff>(Assert.Single(plan.Bound(second))).Holder);
        Assert.Equal(LifetimeRelease.Guarded, plan.ReleaseOf(moved));
        Assert.Equal(LifetimeRelease.None, plan.ReleaseOf(binding));
    }

    [Theory]
    [InlineData("while")]
    [InlineData("for-condition")]
    [InlineData("for-step")]
    [InlineData("foreach")]
    [InlineData("statement")]
    [InlineData("deconstruction")]
    [InlineData("with")]
    [InlineData("return")]
    [InlineData("switch-arm")]
    public void EveryHostOfAMovingPatternHandsItsSourceToTheBinding(string host)
    {
        var source = f.Local("source", f.Optional(f.Token), OwnershipKind.Owned);
        var binding = f.Local("binding", f.Token, OwnershipKind.Owned);
        var pattern = MovingPattern(binding);
        var test = new IsPatternExpression(HandBuiltModel.Node(), Ref(source), pattern, f.Boolean);
        var arm = new SwitchArm(HandBuiltModel.Node(), pattern, null, HandBuiltModel.Literal(f.Int32, 1));
        Statement statement = host switch
        {
            "while" => new WhileStatement(test, HandBuiltModel.Block()),
            "for-condition" => new ForStatement(null, test, null, HandBuiltModel.Block()),
            "for-step" => new ForStatement(null, f.Condition(), test, HandBuiltModel.Block()),
            "foreach" => new ForEachStatement(f.Local("item", f.Int32), test, HandBuiltModel.Block()),
            "statement" => Run(test),
            "deconstruction" => new TupleDeconstructionStatement([f.Local("a", f.Boolean), f.Local("b", f.Int32)], f.Tuple(test, HandBuiltModel.Literal(f.Int32, 2))),
            "with" => With(test, HandBuiltModel.Block()),
            "return" => Return(test),
            _ => Declare(f.Local("n", f.Int32), new SwitchExpression(HandBuiltModel.Node(), Ref(source), [arm], f.Int32)),
        };
        object scope = host switch
        {
            "for-step" => test,
            "switch-arm" => arm,
            _ => statement,
        };

        var plan = LocalLifetimes.Plan(new FlowGraphs(), HandBuiltModel.Block(Declare(source, f.New(1)), statement));

        var handoff = Assert.IsType<PatternHandoff>(Assert.Single(plan.Bound(scope)));
        Assert.Same(source, handoff.Holder);
        Assert.Same(handoff, plan.Taken(host == "switch-arm" ? arm : test));
        Assert.NotEqual(LifetimeRelease.None, plan.ReleaseOf(binding));
    }

    [Fact]
    public void AMovingConditionOverTheForInitializersLocalHandsItOverEachRound()
    {
        var current = f.Local("current", f.Optional(f.Token), OwnershipKind.Owned);
        var test = new IsPatternExpression(HandBuiltModel.Node(), Ref(current), MovingPattern(f.Local("node", f.Token, OwnershipKind.Owned)), f.Boolean);
        var loop = new ForStatement(Declare(current, f.Call(Maybe())), test, null, HandBuiltModel.Block());

        var plan = LocalLifetimes.Plan(new FlowGraphs(), HandBuiltModel.Block(loop));

        Assert.Same(current, Assert.IsType<PatternHandoff>(Assert.Single(plan.Bound(loop))).Holder);
    }

    [Fact]
    public void AMovingOperandOfAConjunctionIsHandedOff()
    {
        var source = f.Local("source", f.Optional(f.Token), OwnershipKind.Owned);
        var moving = MovingPattern(f.Local("held", f.Token, OwnershipKind.Owned));
        var conjunction = new ConjunctionPattern(HandBuiltModel.Node(), f.Token, [new TypeTestPattern(HandBuiltModel.Node(), f.Token, null), moving]);
        var test = new IsPatternExpression(HandBuiltModel.Node(), Ref(source), conjunction, f.Boolean);
        var branch = new IfStatement(test, HandBuiltModel.Block(), null);

        var plan = LocalLifetimes.Plan(new FlowGraphs(), HandBuiltModel.Block(Declare(source, f.New(1)), branch));

        var handoff = Assert.IsType<PatternHandoff>(Assert.Single(plan.Bound(branch)));
        Assert.Same(moving, handoff.Site.Pattern);
        Assert.Same(source, handoff.Holder);
    }

    [Fact]
    public void ASelectionOfOwnedLocalsIsHeldAndEachSelectedLocalHandsItsValueOver()
    {
        var maybe = f.Local("maybe", f.Optional(f.Token), OwnershipKind.Owned);
        var fallback = f.Local("fallback", f.Token, OwnershipKind.Owned);
        var left = Ref(maybe);
        var right = Ref(fallback);
        var selection = new CoalesceExpression(HandBuiltModel.Node(), left, right, f.Token);
        var binding = f.Local("t", f.Token, OwnershipKind.Owned);
        var test = new IsPatternExpression(HandBuiltModel.Node(), selection, MovingPattern(binding), f.Boolean);
        var branch = new IfStatement(test, HandBuiltModel.Block(Run(f.Call(f.Take, Ref(binding)))), null);

        var plan = LocalLifetimes.Plan(new FlowGraphs(), HandBuiltModel.Block(Declare(maybe, f.New(1)), Declare(fallback, f.New(2)), branch));

        var handoff = Assert.IsType<PatternHandoff>(Assert.Single(plan.Bound(branch)));
        Assert.True(handoff.Temporary);
        Assert.Same(selection, handoff.Holder);
        Assert.Contains(plan.MarksAfter(left), mark => ReferenceEquals(mark.Owner, maybe));
        Assert.Contains(plan.MarksAfter(right), mark => ReferenceEquals(mark.Owner, fallback));
    }

    [Fact]
    public void AnExpressionLambdasBodyIsTheScopeOfItsMovingPattern()
    {
        var test = new IsPatternExpression(HandBuiltModel.Node(), f.Call(Maybe()), MovingPattern(f.Local("t", f.Token, OwnershipKind.Owned)), f.Boolean);
        var lambda = new LambdaExpression(HandBuiltModel.Node(), [], test, null, false, f.Model.Interner.GetOrCreateFunctionType([], f.Boolean));

        var plan = LocalLifetimes.Plan(new FlowGraphs(), HandBuiltModel.Block(Declare(f.Local("ok", lambda.Type), lambda)));

        var handoff = Assert.IsType<PatternHandoff>(Assert.Single(plan.Bound(test)));
        Assert.True(handoff.Temporary);
        Assert.NotEqual(LifetimeRelease.None, plan.ReleaseOf(handoff.Site.Binding));
    }

    [Theory]
    [InlineData("affine")]
    [InlineData("ref-call")]
    public void AnUntrackedBindingOrARefResultIsNoPatternSource(string shape)
    {
        Expression scrutinee;
        LocalVariable binding;
        var statements = new List<Statement>();
        if(shape == "affine")
        {
            var source = f.Local("source", f.Optional(f.Once), OwnershipKind.Owned);
            statements.Add(Declare(source, f.New(1, f.Once)));
            scrutinee = Ref(source);
            binding = f.Local("k", f.Once, OwnershipKind.Owned);
        }
        else
        {
            var slot = new Method("Slot", f.Token, [], new MemberModifiers { IsStatic = true, IsRef = true }) { DeclaringType = f.Sink };
            scrutinee = f.Call(slot);
            binding = f.Local("k", f.Token, OwnershipKind.Owned);
        }

        var branch = new IfStatement(new IsPatternExpression(HandBuiltModel.Node(), scrutinee, MovingPattern(binding), f.Boolean), HandBuiltModel.Block(), null);
        statements.Add(branch);

        var plan = LocalLifetimes.Plan(new FlowGraphs(), HandBuiltModel.Block([.. statements]));

        Assert.Empty(plan.Bound(branch));
    }

    [Theory]
    [InlineData("replace")]
    [InlineData("clone")]
    public void AFreshValueOfAnOperatorIsAHeldTemporary(string shape)
    {
        var slot = f.Local("slot", f.Token, OwnershipKind.Owned);
        Expression scrutinee = shape == "replace"
            ? new ReplaceExpression(HandBuiltModel.Node(), Ref(slot), f.New(2), f.Token)
            : new CloneExpression(HandBuiltModel.Node(), Ref(slot));
        var branch = new IfStatement(new IsPatternExpression(HandBuiltModel.Node(), scrutinee, MovingPattern(f.Local("k", f.Token, OwnershipKind.Owned)), f.Boolean), HandBuiltModel.Block(), null);

        var plan = LocalLifetimes.Plan(new FlowGraphs(), HandBuiltModel.Block(Declare(slot, f.New(1)), branch));

        var handoff = Assert.IsType<PatternHandoff>(Assert.Single(plan.Bound(branch)));
        Assert.True(handoff.Temporary);
        Assert.Same(scrutinee, handoff.Holder);
    }

    [Fact]
    public void AReplacedInOwnedLocalIsMovedSoItsScopeDoesNotReleaseIt()
    {
        var page = f.Local("page", f.Token, OwnershipKind.Owned);
        var declaration = Declare(page, f.New(1));
        var field = new Field("current", f.Token, OwnershipKind.Owned, default) { DeclaringType = f.Sink };
        var replace = new ReplaceExpression(HandBuiltModel.Node(), Ref(field), Ref(page), f.Token);

        var plan = LocalLifetimes.Plan(new FlowGraphs(), HandBuiltModel.Block(declaration, Run(replace)));

        Assert.Equal(LifetimeRelease.None, plan.ReleaseOf(declaration));
    }

    private Method Maybe()
    {
        return new Method("Maybe", f.Optional(f.Token), [], new MemberModifiers { IsStatic = true, IsOwned = true }) { DeclaringType = f.Sink };
    }

    private static TypeTestPattern MovingPattern(LocalVariable binding)
    {
        return new TypeTestPattern(HandBuiltModel.Node(), binding.Type, binding) { MovesScrutinee = true };
    }
}