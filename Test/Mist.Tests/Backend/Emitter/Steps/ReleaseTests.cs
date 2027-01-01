using System.Collections.Immutable;
using Mist.Backends.CSharpTranspiler.Emitter.Check;
using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.Backends.CSharpTranspiler.Emitter.Steps;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltModel;

namespace Mist.Tests.Backend.Emitter.Steps;

[Trait("Tier", "2")]
public sealed class ReleaseTests
{
    private readonly LifetimeFragments f = new();

    private static LifetimePlan Plan(params LocalDeclarationStatement[] declarations)
    {
        return new LifetimePlan(new FlowGraphs(), declarations.ToDictionary(declaration => declaration.Local));
    }

    private List<LoweredStatement> Lower(Method method, LifetimePlan plan, object? receiver = null, TypeSubstitution? closing = null, LoanSources? temporaries = null)
    {
        var request = TestRequests.Create(method, method.Body!, closing ?? TypeSubstitution.Empty, plan, new([]),
            f.Boolean, f.Int32, receiver, temporaries);
        return BodyLowering.Lower(request).Block.Statements;
    }

    [Fact]
    public void AReturnDisarmsOnlyTheGuardOfTheValueHandedOn()
    {
        var first = LifetimeFragments.Declare(f.Local("a"), f.New(1));
        var second = LifetimeFragments.Declare(f.Local("b"), f.New(2));
        var moved = LifetimeFragments.Ref(first.Local);
        var body = Block(LifetimeFragments.Declare(f.Flag, Literal(f.Boolean, true)), first, second, f.If(Block(LifetimeFragments.Return(moved))));
        var method = new Method("Pick", f.Token, [], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink, Body = body };
        var plan = Plan(first, second);
        plan.Owe(first.Local);
        plan.Owe(second.Local);
        plan.Mark(moved, first.Local, false);

        var steps = Lower(method, plan);

        Assert.Same(f.Flag, Assert.IsType<Declare>(steps[0]).Local.Origin);
        var flag = Assert.IsType<Declare>(steps[2]);
        Assert.True(flag.Initial is Copy { Value: Constant { Value: true } });
        var outer = Assert.IsType<OnExit>(steps[3]);
        var guard = Assert.IsType<Branch>(Assert.Single(outer.Cleanup.Statements));
        Assert.Same(flag.Local, Assert.IsType<LocalValue>(guard.Condition).Local);
        Assert.Same(first, Assert.IsType<Release>(Assert.Single(guard.Then.Statements)).Origin);
        var inner = Assert.IsType<OnExit>(outer.During.Statements[1]);
        Assert.Same(second, Assert.IsType<Release>(Assert.Single(inner.Cleanup.Statements)).Origin);
        var path = Assert.IsType<Branch>(Assert.Single(inner.During.Statements)).Then;
        Assert.True(path.Statements is [Declare, Store { Value: Constant { Value: false } }, Return]);
        Assert.Same(flag.Local, Assert.IsType<Store>(path.Statements[1]).Target.Root);
    }

    [Fact]
    public void ParametersEndLastToFirstBeforeTheReceiver()
    {
        var receiver = new object();
        var first = LifetimeFragments.Owned("a", f.Token);
        var second = LifetimeFragments.Owned("b", f.Token);
        var method = new Method("Finish", f.Void, [first, second], default) { DeclaringType = f.Token, Body = Block() };
        var plan = Plan();
        foreach(var owner in new[] { receiver, first, second })
        {
            plan.Cover(owner);
            plan.Owe(owner);
        }

        var outer = Assert.IsType<OnExit>(Assert.Single(Lower(method, plan, receiver)));
        var middle = Assert.IsType<OnExit>(Assert.Single(outer.During.Statements));
        var inner = Assert.IsType<OnExit>(Assert.Single(middle.During.Statements));
        Assert.Same(second, Assert.IsType<Release>(Assert.Single(inner.Cleanup.Statements)).Origin);
        Assert.Same(first, Assert.IsType<Release>(Assert.Single(middle.Cleanup.Statements)).Origin);
        Assert.True(outer.Cleanup.Statements is [Release { Target: LocalPlace { Local.Kind: LoweredLocalKind.Self } }]);
    }

    [Fact]
    public void StorageIsReadAtExitInDeclarationOrder()
    {
        var method = f.HolderDrop(Block());
        var plan = Plan();
        foreach(var field in new[] { f.First, f.Second })
        {
            plan.Cover(field);
            plan.Owe(field);
        }

        var outer = Assert.IsType<OnExit>(Assert.Single(Lower(method, plan)));
        var inner = Assert.IsType<OnExit>(Assert.Single(outer.During.Statements));
        var first = Assert.IsType<Release>(Assert.Single(inner.Cleanup.Statements));
        var second = Assert.IsType<Release>(Assert.Single(outer.Cleanup.Statements));
        Assert.Same(f.First, Assert.IsType<MemberPlace>(first.Target).Field);
        Assert.Same(f.Second, Assert.IsType<MemberPlace>(second.Target).Field);
    }

    [Fact]
    public void ARelevantParameterCanOweAReleaseWithoutAutomaticCoverage()
    {
        var input = new Parameter("input", f.Shared);
        var method = f.Function("Observe", Block(), input);
        var plan = Plan();
        plan.Cover(input, automaticallyDrops: false);
        plan.Follow(input);
        plan.Owe(input);

        var held = Assert.IsType<OnExit>(Assert.Single(Lower(method, plan)));
        Assert.Same(input, Assert.IsType<Release>(Assert.Single(held.Cleanup.Statements)).Origin);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheSameGenericPlanKeepsOnlyTheLinearClosingsRelease(bool linear)
    {
        var open = f.Open();
        open.ConstraintsList.Clear();
        open.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Affine));
        var input = LifetimeFragments.Owned("input", open);
        var declaration = LifetimeFragments.Declare(f.Local("held", open), LifetimeFragments.Ref(input));
        var method = f.Function("Keep", Block(declaration), input);
        method.TypeParametersList.Add(open);
        var plan = Plan(declaration);
        plan.Owe(declaration.Local);
        var closed = linear ? f.Token : f.Once;

        var steps = Lower(method, plan, closing: TypeSubstitution.Empty.With(open, closed));

        Assert.Same(closed, Assert.IsType<Declare>(steps[0]).Local.Type);
        Assert.Equal(linear, steps is [Declare, OnExit { Cleanup.Statements: [Release] }]);
        Assert.Equal(linear ? 2 : 1, steps.Count);
    }

    [Fact]
    public void ASelectedArgumentDisarmsOnlyItsChosenOwnerAfterTheLastInput()
    {
        var first = LifetimeFragments.Declare(f.Local("first"), f.New(1));
        var second = LifetimeFragments.Declare(f.Local("second"), f.New(2));
        var left = LifetimeFragments.Ref(first.Local);
        var right = LifetimeFragments.Ref(second.Local);
        var selected = new SwitchExpression(Node(), f.Condition(),
            [new SwitchArm(Node(), new CatchAllPattern(Node(), f.Boolean, null), f.Condition(), left),
                new SwitchArm(Node(), new CatchAllPattern(Node(), f.Boolean, null), null, right)], f.Token);
        var later = f.Call(f.Risky);
        var call = f.Call(f.Pair, selected, later);
        var plan = Plan(first, second);
        var choice = new ArgumentSelection(selected, later, [left, right]);
        plan.DeferSelection(choice, right, second.Local, null);
        plan.DeferSelection(choice, left, first.Local, null);
        var body = Block(LifetimeFragments.Declare(f.Flag, Literal(f.Boolean, true)), first, second, LifetimeFragments.Run(call));

        var outer = Assert.Single(Lower(f.Function("Send", body), plan).OfType<OnExit>());
        var steps = Assert.Single(outer.During.Statements.OfType<OnExit>()).During.Statements;
        var split = Assert.Single(steps.OfType<Branch>(), branch => branch.Origin == selected.Arms[0]);
        var saved = Assert.Single(split.Then.Statements.OfType<Store>(), store => store.Origin == left);
        Assert.Equal(choice.ChoiceAt(left), Assert.IsType<Constant>(saved.Value).Value);
        var fallback = Assert.Single(split.Otherwise!.Statements.OfType<Store>(), store => store.Origin == right);
        Assert.Equal(choice.ChoiceAt(right), Assert.IsType<Constant>(fallback.Value).Value);
        Assert.Same(saved.Target.Root, fallback.Target.Root);
        var last = steps.FindIndex(step => step is Declare { Initial: Call } && step.Origin == later);
        Assert.True(last > steps.IndexOf(split));
        foreach(var (leaf, owner) in new[] { (right, second.Local), (left, first.Local) })
        {
            var test = Assert.IsType<Declare>(steps[++last]);
            var equality = Assert.IsType<BinaryOperation>(test.Initial);
            Assert.Equal(BinaryOperatorKind.Equal, equality.Kind);
            Assert.Same(saved.Target.Root, Assert.IsType<LocalValue>(equality.Left).Local);
            Assert.Equal(choice.ChoiceAt(leaf), Assert.IsType<Constant>(equality.Right).Value);
            var handoff = Assert.IsType<Branch>(steps[++last]);
            Assert.Same(test.Local, Assert.IsType<LocalValue>(handoff.Condition).Local);
            var update = Assert.IsType<Store>(Assert.Single(handoff.Then.Statements));
            Assert.Same(owner, Assert.IsType<LocalPlace>(update.Target).Local.Origin);
            Assert.False(Assert.IsType<bool>(Assert.IsType<Constant>(update.Value).Value));
        }

        Assert.Same(call, steps[last + 1].Origin);
    }

    [Fact]
    public void ASelectedTemporaryIsProtectedThroughTheNextInputOnlyWhenProduced()
    {
        var held = LifetimeFragments.Declare(f.Local("held"), f.New(1));
        var named = LifetimeFragments.Ref(held.Local);
        var fresh = f.New(2);
        var selected = f.Selected("switch", named, fresh);
        var later = f.Call(f.Risky);
        var call = f.Call(f.Pair, selected, later);
        var body = Block(LifetimeFragments.Declare(f.Flag, Literal(f.Boolean, true)), held, LifetimeFragments.Run(call));
        var method = f.Function("Send", body);
        var exits = new LifetimeExits();
        exits.Fail(later, ImmutableDictionary<object, Holding>.Empty.Add(fresh, Holding.Owned), null);
        exits.Fail(call, ImmutableDictionary<object, Holding>.Empty.Add(fresh, Holding.Unowned), null);
        var plan = new LifetimePlan(new FlowGraphs(), new Dictionary<LocalVariable, LocalDeclarationStatement> { [held.Local] = held }) { Exits = exits };
        plan.Cover(fresh);
        plan.HoldOperand(fresh);
        plan.Owe(fresh);
        plan.Mark(later, fresh, false, atArgument: true);
        plan.DeferSelection(new ArgumentSelection(selected, later, [named, fresh]), named, held.Local, null);
        var request = TestRequests.Create(method, body, TypeSubstitution.Empty, plan, new([]), f.Boolean, f.Int32);

        var outer = Assert.Single(BodyCheck.Lower(request).Block.Statements.OfType<OnExit>());
        var guard = Assert.Single(outer.During.Statements.OfType<OnExit>());
        Assert.Same(fresh, guard.Origin);
        Assert.Contains(guard.During.Statements, step => step.Origin == later);
        Assert.True(guard.Cleanup.Statements is [Branch { Then.Statements: [Release] }]);
    }

    [Fact]
    public void ANewOperandStaysHeldUntilTheLaterArgumentSucceeds()
    {
        var value = f.New(1);
        var later = f.Call(f.Risky);
        var send = f.Call(f.Pair, value, later);
        var plan = Plan();
        plan.Cover(value);
        plan.HoldOperand(value);
        plan.Owe(value);
        plan.Mark(later, value, false, atArgument: true);

        var steps = Lower(f.Function("Send", Block(LifetimeFragments.Run(send))), plan);

        var scope = Assert.IsType<OnExit>(steps[2]);
        Assert.True(scope.During.Statements is [Declare { Initial: Call }, Store { Value: Constant { Value: false } }, Evaluate { Operation: Call }]);
        Assert.True(scope.Cleanup.Statements is [Branch { Then.Statements: [Release] }]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ReplaceEvaluatesTheInputBeforeReadingAndEndsOnlyADiscardedResult(bool discard)
    {
        var replacement = new ReplaceExpression(Node(), LifetimeFragments.Ref(f.First), f.New(2), f.Token);
        var plan = Plan();
        if(discard)
        {
            plan.EndAtStatement(replacement);
        }

        var method = new Method("Rotate", discard ? f.Void : f.Token, [], default)
        {
            DeclaringType = f.Holder,
            Body = Block(discard ? LifetimeFragments.Run(replacement) : LifetimeFragments.Return(replacement)),
        };

        var steps = Lower(method, plan);

        var incoming = Assert.IsType<Declare>(steps[0]);
        _ = Assert.IsType<Construct>(incoming.Initial);
        var old = Assert.IsType<Declare>(steps[1]);
        _ = Assert.IsType<Read>(old.Initial);
        var store = Assert.IsType<Store>(steps[2]);
        Assert.Same(incoming.Local, Assert.IsType<LocalValue>(store.Value).Local);
        if(discard)
        {
            _ = Assert.IsType<Release>(steps[^1]);
        }
        else
        {
            Assert.Same(old.Local, Assert.IsType<LocalValue>(Assert.IsType<Return>(steps[^1]).Value).Local);
            Assert.DoesNotContain(steps, step => step is Release);
        }
    }

    [Fact]
    public void SwapCapturesBothSidesBeforeEitherWriteAndNeverEndsTheContents()
    {
        var swap = new SwapExpression(Node(), LifetimeFragments.Ref(f.First), LifetimeFragments.Ref(f.Second), f.Void);
        var method = new Method("Swap", f.Void, [], default) { DeclaringType = f.Holder, Body = Block(LifetimeFragments.Run(swap)) };

        var steps = Lower(method, Plan());

        Assert.True(steps is [Declare { Initial: Read }, Declare { Initial: Read }, Store, Store]);
        var first = Assert.IsType<Store>(steps[2]);
        var second = Assert.IsType<Store>(steps[3]);
        Assert.Same(f.First, Assert.IsType<MemberPlace>(first.Target).Field);
        Assert.Same(f.Second, Assert.IsType<MemberPlace>(second.Target).Field);
        Assert.Same(Assert.IsType<Declare>(steps[1]).Local, Assert.IsType<LocalValue>(first.Value).Local);
        Assert.Same(Assert.IsType<Declare>(steps[0]).Local, Assert.IsType<LocalValue>(second.Value).Local);
    }

    [Fact]
    public void AssignmentInstallsTheIncomingValueEvenIfEndingTheOldOneFails()
    {
        var write = LifetimeFragments.Store(f.First, f.New(9));
        var method = new Method("Reset", f.Void, [], default) { DeclaringType = f.Holder, Body = Block(LifetimeFragments.Run(write)) };
        var plan = Plan();
        plan.Replace(write, null, Holding.Owned);

        var steps = Lower(method, plan);

        var replace = Assert.IsType<OnExit>(steps[^1]);
        Assert.True(replace.During.Statements is [Declare { Initial: Read }, Declare { Initial: Test }, Branch { Then.Statements: [Release] }]);
        Assert.True(replace.Cleanup.Statements is [Store { Target: MemberPlace }]);
    }

    [Fact]
    public void AnInitializerReceiverEndsAfterTheReadBeforeTheNextStatement()
    {
        var made = f.New(13);
        var read = new Method("Read", f.Int32, [], default) { DeclaringType = f.Token };
        var select = new MemberAccessExpression(Node(), made, read.Name, read.ReturnType);
        var call = new InvocationExpression(Node(), select, [], f.Int32, read, []);
        var id = LifetimeFragments.Declare(f.Local("id", f.Int32), call);
        var method = f.Function("Temporary", Block(id, LifetimeFragments.Run(f.Call(f.Risky))));
        var owners = new LoanSources(_ => [], root => root == call ? [made] : [], _ => [made], _ => [made]);

        var steps = Lower(method, Plan(), temporaries: owners);

        Assert.True(steps is [Declare, LoweredBlock, Evaluate]);
        var evaluation = Assert.IsType<LoweredBlock>(steps[1]);
        var held = Assert.IsType<OnExit>(evaluation.Statements[^1]);
        Assert.True(held.During.Statements is [Declare { Initial: Construct }, Store, Store { Value: Constant { Value: true } }, Declare { Initial: Call }, Store]);
        Assert.True(held.Cleanup.Statements is [Branch { Then.Statements: [Release] }]);
    }

    [Fact]
    public void ALocalFilledBesideALentTemporaryIsHeldBeforeThatTemporaryEnds()
    {
        var lent = f.New(1);
        var from = new Method("From", f.Token, [new Parameter("t", f.Token, new ParameterModifier(IsReadonly: false, IsRef: false, OwnershipKind.Frozen))],
            new MemberModifiers { IsStatic = true })
        { DeclaringType = f.Sink };
        var made = LifetimeFragments.Declare(f.Local("made"), f.Call(from, lent));
        var method = f.Function("Fill", Block(made, LifetimeFragments.Run(f.Call(f.Risky))));
        var plan = Plan(made);
        plan.Owe(made.Local);
        var owners = new LoanSources(_ => [], root => root == made.Initializer ? [lent] : [], _ => [], _ => []);

        var steps = Lower(method, plan, temporaries: owners);

        Assert.True(steps is [Declare { Initial: null }, Declare { Local.Kind: LoweredLocalKind.OwnershipFlag, Initial: Copy { Value: Constant { Value: false } } }, OnExit]);
        var owns = Assert.IsType<Declare>(steps[1]).Local;
        var holding = Assert.IsType<OnExit>(steps[2]);
        var guard = Assert.IsType<Branch>(Assert.Single(holding.Cleanup.Statements));
        Assert.Same(owns, Assert.IsType<LocalValue>(guard.Condition).Local);
        Assert.Same(made, Assert.IsType<Release>(Assert.Single(guard.Then.Statements)).Origin);
        Assert.True(holding.During.Statements is [LoweredBlock, Evaluate]);
        var lending = Assert.IsType<OnExit>(Assert.IsType<LoweredBlock>(holding.During.Statements[0]).Statements[^1]);
        Assert.True(lending.Cleanup.Statements is [Branch { Then.Statements: [Release] }]);
        Assert.True(lending.During.Statements is [.., Store { Target: LocalPlace filled }, Store { Target: LocalPlace armed, Value: Constant { Value: true } }]
            && filled.Local.Origin == made.Local && armed.Local == owns);
    }

    [Fact]
    public void AnAbsentReceiverLeavesTheArgumentOwnedByItsCaller()
    {
        var box = new Parameter("box", f.Box);
        var token = LifetimeFragments.Owned("value", f.Token);
        var argument = LifetimeFragments.Ref(token);
        var call = f.CallOn(LifetimeFragments.Ref(box), false, argument);
        var method = f.Function("Send", Block(LifetimeFragments.Run(call)), box, token);
        var plan = Plan();
        plan.Cover(token);
        plan.Owe(token);
        plan.Mark(argument, token, false, gate: call);

        var steps = Lower(method, plan);

        var held = Assert.IsType<OnExit>(steps[1]);
        Assert.True(held.During.Statements is [Declare { Initial: Copy }, Declare { Initial: Copy }, Declare { Initial: Test { Kind: TestKind.IsPresent } },
            Branch { Then.Statements: [Store { Value: Constant { Value: false } }] }, Evaluate { Operation: Call }]);
    }

    [Fact]
    public void ABorrowClosedOverAClassTakesTheReferenceByValue()
    {
        var token = LifetimeFragments.Owned("value", f.Token);
        var borrow = LifetimeFragments.Owned("loan", f.Open(), OwnershipKind.Borrowed);
        var lend = f.Function("Lend", Block(), borrow);
        var callee = new MemberAccessExpression(Node(), new TypeReferenceExpression(Node(), f.Sink), lend.Name, f.Void);
        var call = new InvocationExpression(Node(), callee, [LifetimeFragments.Ref(token)], f.Void, lend, [f.Token]);
        var method = f.Function("Send", Block(LifetimeFragments.Run(call)), token);

        var steps = Lower(method, Plan());

        var copy = Assert.IsType<Declare>(steps[0]);
        var argument = Assert.Single(Assert.IsType<Call>(Assert.IsType<Evaluate>(steps[1]).Operation).Arguments);
        Assert.Equal(ArgumentPassing.Value, argument.Passing);
        Assert.Same(copy.Local, Assert.IsType<LocalValue>(argument.Value).Local);
    }

    [Fact]
    public void TakingAClassFieldInstallsAFreshDefaultAndReturnsThePreviousValue()
    {
        var take = new ReplaceExpression(Node(), LifetimeFragments.Ref(f.First), new DefaultExpression(Node(), f.Token), f.Token, isTake: true);
        var method = new Method("Take", f.Token, [], default) { DeclaringType = f.Holder, Body = Block(LifetimeFragments.Return(take)) };

        var steps = Lower(method, Plan());

        Assert.True(steps is [
            Declare { Initial: Construct { Type: var type }, Local: var fresh },
            Declare { Initial: Read { Place: MemberPlace { Member: var read } }, Local: var previous },
            Store { Target: MemberPlace { Member: var written }, Value: LocalValue installed },
            Return { Value: LocalValue result }]
            && type == f.Token && read == f.First && written == f.First && installed.Local == fresh && result.Local == previous);
    }
}