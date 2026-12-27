using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class YieldedReadsTests
{
    private readonly LifetimeFragments f = new();

    private readonly ClassType owner = HandBuiltModel.Class("C");

    private readonly Field held;

    public YieldedReadsTests()
    {
        held = new Field("held", f.Shared, OwnershipKind.Unrestricted, default) { DeclaringType = owner };
    }

    [Theory]
    [InlineData("makes", true)]
    [InlineData("calls-maker", true)]
    [InlineData("calls-itself", false)]
    [InlineData("calls-storage", false)]
    [InlineData("calls-bodiless", false)]
    [InlineData("makes-or-nothing", true)]
    [InlineData("makes-or-stores", false)]
    [InlineData("makes-around-held", false)]
    [InlineData("makes-self-keeping", false)]
    [InlineData("aliases-storage", false)]
    [InlineData("local-already-ended", false)]
    [InlineData("throws", false)]
    [InlineData("stored", false)]
    [InlineData("filled", false)]
    [InlineData("auto", false)]
    [InlineData("forwards-auto", false)]
    [InlineData("forwards-maker", true)]
    [InlineData("forwards-itself", false)]
    [InlineData("no-getter", false)]
    public void AGetterYieldsOnlyWhenItMakesEveryValueItReturns(string body, bool yields)
    {
        var property = Declared(Getter(body));

        Assert.Equal(yields, YieldedReads.Yields(new FlowGraphs(), Read(property)));
        Assert.Equal(yields, YieldedReads.Yields(new FlowGraphs(), new PropertyReferenceExpression(HandBuiltModel.Node(), property)));
    }

    [Theory]
    [InlineData("spawns", true)]
    [InlineData("block", true)]
    [InlineData("spawned-local", true)]
    [InlineData("stored-local", false)]
    [InlineData("handed-over", false)]
    [InlineData("constructed", false)]
    public void ATaskGetterYieldsOnlyWhatItSpawns(string body, bool yields)
    {
        Assert.Equal(yields, YieldedReads.Yields(new FlowGraphs(), ReadTask(f.Task, TaskGetter(body))));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void ASpawnedTasksResultIsSharedWhenItsMethodReturnsStorage(bool stores, bool shares)
    {
        var task = f.TaskOf(f.Shared);
        Expression result = stores ? Ref(held) : Fresh(f.Shared);
        var fetch = new Method("Fetch", task, [], new MemberModifiers { IsStatic = true, IsAsync = true }) { DeclaringType = f.Sink, Body = HandBuiltModel.Block(Return(result)) };
        var read = ReadTask(task, new PropertyAccessor { ExpressionBody = new AsyncExpression(HandBuiltModel.Node(), f.Call(fetch), task, isLift: false) });

        Assert.True(YieldedReads.Yields(new FlowGraphs(), read));
        Assert.Equal(shares, YieldedReads.SharesResult(new FlowGraphs(), read));
        Assert.Equal(!shares, EndedValues.OwesResult(new FlowGraphs(), read));
    }

    [Fact]
    public void TwoGettersThatReadEachOtherAreSettled()
    {
        var bodies = new[] { new PropertyAccessor(), new PropertyAccessor() };
        var (first, second) = (Declared(bodies[0]), Declared(bodies[1]));
        (bodies[0].ExpressionBody, bodies[1].ExpressionBody) = (Read(second), Read(first));

        Assert.False(YieldedReads.Yields(new FlowGraphs(), Read(first)));
    }

    [Theory]
    [InlineData("ref")]
    [InlineData("clr")]
    [InlineData("intrinsic")]
    public void AGetterThatLendsOrHasNoMistBodyYieldsNothing(string modifier)
    {
        var modifiers = new MemberModifiers { IsRef = modifier == "ref", IsClrProjected = modifier == "clr", IsIntrinsic = modifier == "intrinsic" };

        Assert.False(YieldedReads.Yields(new FlowGraphs(), Read(Declared(Getter("makes"), modifiers))));
    }

    [Theory]
    [InlineData("auto")]
    [InlineData("makes")]
    public void AnAbstractGetterYieldsNothingBecauseItsAnswerIsUnknown(string body)
    {
        var declaring = new AbstractType("I", "P", new Scope(null), null, null);
        var property = new Property("R", f.Shared, default) { DeclaringType = declaring, Getter = Getter(body) };

        Assert.False(YieldedReads.Yields(new FlowGraphs(), Read(property)));
    }

    [Theory]
    [InlineData("makes", false, true)]
    [InlineData("makes", true, false)]
    [InlineData("returns-operand", false, false)]
    public void AnOperatorYieldsOnlyWhenItMakesItsResult(string body, bool intrinsic, bool yields)
    {
        var left = new Parameter("a", f.Shared);
        Expression result = body == "makes" ? Fresh(f.Shared) : Ref(left);
        var plus = new Operator(OperatorKind.Plus, f.Shared, [left, new Parameter("b", f.Shared)], new MemberModifiers { IsStatic = true, IsIntrinsic = intrinsic })
        {
            Body = HandBuiltModel.Block(Return(result)),
        };
        var operand = Ref(f.Local("v", f.Shared));

        Assert.Equal(yields, YieldedReads.Yields(new FlowGraphs(), new BinaryExpression(HandBuiltModel.Node(), operand, BinaryOperatorKind.Add, operand, f.Shared) { Operator = plus }));
    }

    [Theory]
    [InlineData("makes", true)]
    [InlineData("auto", false)]
    public void ADiscardedRelevantReadEndsAtItsStatementUnderAnyCast(string body, bool ends)
    {
        var lifetime = ends ? DiscardedLifetime.Statement : DiscardedLifetime.None;
        var read = Read(Declared(Getter(body)));
        var hidden = new CastExpression(HandBuiltModel.Node(), read, f.Model.Type("Object"), [], f.Model.Type("Object"));

        Assert.Equal(lifetime, EndedValues.Discard(new FlowGraphs(), read));
        Assert.Equal(lifetime, EndedValues.Discard(new FlowGraphs(), hidden));
    }

    [Fact]
    public void ADiscardedTaskReadIsAwaitedAtItsScopesEndUnderAnyCast()
    {
        var read = ReadTask(f.Task, TaskGetter("spawns"));
        var hidden = new CastExpression(HandBuiltModel.Node(), read, f.Model.Type("Object"), [], f.Model.Type("Object"));

        Assert.Equal([read], EndedValues.AwaitedAtExit(new FlowGraphs(), read));
        Assert.Equal([read], EndedValues.AwaitedAtExit(new FlowGraphs(), hidden));
        Assert.Empty(EndedValues.AwaitedAtExit(new FlowGraphs(), Ref(f.Local("t", f.Task))));
    }

    private Property Declared(PropertyAccessor? getter, MemberModifiers modifiers = default)
    {
        return new Property("R", f.Shared, modifiers) { DeclaringType = owner, Getter = getter };
    }

    private MemberAccessExpression Read(Property property)
    {
        return new MemberAccessExpression(HandBuiltModel.Node(), Ref(f.Local("c", owner)), property.Name, property.Type, member: new PropertyResult(property, owner, []));
    }

    private MemberAccessExpression ReadTask(IMistType task, PropertyAccessor getter)
    {
        return Read(new Property("W", task, default) { DeclaringType = owner, Getter = getter });
    }

    private PropertyAccessor TaskGetter(string body)
    {
        var pending = new Field("pending", f.Task, OwnershipKind.Unrestricted, default) { DeclaringType = owner };
        var started = f.Local("t", f.Task);
        var spawn = new AsyncExpression(HandBuiltModel.Node(), f.Call(Static("Slow", f.Task, isAsync: true, Return(HandBuiltModel.Literal(f.Int32, 1L)))), f.Task, isLift: false);
        return body switch
        {
            "spawns" => new PropertyAccessor { ExpressionBody = spawn },
            "block" => new PropertyAccessor { ExpressionBody = new AsyncBlockExpression(HandBuiltModel.Node(), HandBuiltModel.Block(), f.Task, false) },
            "spawned-local" => new PropertyAccessor { Body = HandBuiltModel.Block(Declare(started, spawn), Return(Ref(started))) },
            "stored-local" => new PropertyAccessor { Body = HandBuiltModel.Block(Declare(started, spawn), Run(Store(pending, Ref(started))), Return(Ref(started))) },
            "handed-over" => new PropertyAccessor
            {
                ExpressionBody = new AsyncExpression(HandBuiltModel.Node(), f.Call(Static("Wait", f.Task, isAsync: false, Return(Ref(pending)))), f.Task, isLift: false),
            },
            _ => new PropertyAccessor { ExpressionBody = Fresh(f.Task) },
        };
    }

    private Method Static(string name, IMistType returns, bool isAsync, params Statement[] body)
    {
        return new Method(name, returns, [], new MemberModifiers { IsStatic = true, IsAsync = isAsync }) { DeclaringType = f.Sink, Body = HandBuiltModel.Block(body) };
    }

    private PropertyAccessor Calling(Method called)
    {
        return new PropertyAccessor { ExpressionBody = f.Call(called) };
    }

    private NewExpression Around(Expression part, bool keepsItself)
    {
        var view = HandBuiltModel.Class("View");
        view.Modifiers = f.Shared.Modifiers;
        var last = new Field("last", view, OwnershipKind.Unrestricted, new MemberModifiers { IsStatic = true }) { DeclaringType = view };
        var body = keepsItself ? HandBuiltModel.Block(Run(Store(last, new ThisExpression(HandBuiltModel.Node(), view)))) : HandBuiltModel.Block();
        var constructor = new Constructor("View", view, [new Parameter("r", part.Type)], default) { DeclaringType = view, Body = body };
        return new NewExpression(HandBuiltModel.Node(), view, [part], constructor, [], [part.Type]);
    }

    private PropertyAccessor? Getter(string body)
    {
        var forwarding = new PropertyAccessor();
        var alias = f.Local("x", f.Shared);
        switch(body)
        {
            case "no-getter":
                return null;
            case "auto":
                return new PropertyAccessor { IsAuto = true };
            case "stored":
                return new PropertyAccessor { ExpressionBody = Ref(held) };
            case "filled":
                return new PropertyAccessor { ExpressionBody = Store(held, Fresh(f.Shared)) };
            case "calls-maker":
                return Calling(Static("Mk", f.Shared, isAsync: false, Return(Fresh(f.Shared))));
            case "calls-storage":
                return Calling(Static("Get", f.Shared, isAsync: false, Return(Ref(held))));
            case "calls-bodiless":
                return Calling(new Method("Mk", f.Shared, [], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink });
            case "calls-itself":
                var recursive = Static("Again", f.Shared, isAsync: false);
                recursive.Body!.Statements = [Return(f.Call(recursive))];
                return Calling(recursive);
            case "makes-or-nothing":
                return new PropertyAccessor { Body = HandBuiltModel.Block(f.If(HandBuiltModel.Block(Return(new VoidLiteralExpression(HandBuiltModel.Node(), VoidReading.Absence, f.Void)))), Return(Fresh(f.Shared))) };
            case "makes-or-stores":
                return new PropertyAccessor { Body = HandBuiltModel.Block(f.If(HandBuiltModel.Block(Return(Fresh(f.Shared)))), Return(Ref(held))) };
            case "makes-around-held":
                return new PropertyAccessor { ExpressionBody = Around(Ref(held), keepsItself: false) };
            case "makes-self-keeping":
                return new PropertyAccessor { ExpressionBody = Around(HandBuiltModel.Literal(f.Int32, 1L), keepsItself: true) };
            case "aliases-storage":
                return new PropertyAccessor { Body = HandBuiltModel.Block(Declare(alias, Ref(held)), Return(Ref(alias))) };
            case "local-already-ended":
                return new PropertyAccessor { Body = HandBuiltModel.Block(Declare(alias, Fresh(f.Shared)), Return(Ref(alias))) };
            case "throws":
                return new PropertyAccessor { Body = HandBuiltModel.Block() };
            case "forwards-auto":
                return new PropertyAccessor { ExpressionBody = Read(Declared(Getter("auto"))) };
            case "forwards-maker":
                return new PropertyAccessor { ExpressionBody = Read(Declared(Getter("makes"))) };
            case "forwards-itself":
                forwarding.ExpressionBody = Read(Declared(forwarding));
                return forwarding;
            default:
                return new PropertyAccessor { Body = HandBuiltModel.Block(Return(Fresh(f.Shared))) };
        }
    }
}