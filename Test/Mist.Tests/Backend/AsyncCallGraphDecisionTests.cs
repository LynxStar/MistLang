using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

public sealed class AsyncCallGraphDecisionTests
{
    [Theory]
    [Trait("Tier", "1")]
    [InlineData(true)]
    [InlineData(false)]
    public void OnlyALiftIntroducesAClosureForItsOperand(bool lift)
    {
        var built = new HandBuiltModel();
        var integer = built.Type("Int32");
        var task = new ConstructedType(built.Type("Task<>"), [integer]);
        var expression = new AsyncExpression(HandBuiltModel.Node(), HandBuiltModel.Literal(lift ? integer : task), task, lift);

        Assert.Equal(lift, AsyncCallGraph.IsClosure(expression));
    }

    /// <summary>
    /// A lambda, a lifted functor, an async block and a local function run later, in a context of
    /// their own, so their contents are not the enclosing body's. A suppressing <c>async f(x)</c>
    /// still evaluates its call, and its arguments, where it stands.
    /// </summary>
    [Theory]
    [Trait("Tier", "1")]
    [InlineData("lambda", false)]
    [InlineData("lift", false)]
    [InlineData("block", false)]
    [InlineData("function", false)]
    [InlineData("suppression", true)]
    public void OnlyImmediatelyEvaluatedContentsAreTheBodysOwnNodes(string kind, bool evaluatedHere)
    {
        var built = new HandBuiltModel();
        var type = built.Type("Int32");
        var marker = HandBuiltModel.Literal(type, 7);
        object wrapper = kind switch
        {
            "lambda" => new LambdaExpression(HandBuiltModel.Node(), [], marker, null, false, new FunctionType([], type)),
            "lift" => new AsyncExpression(HandBuiltModel.Node(), marker, type, isLift: true),
            "block" => new AsyncBlockExpression(HandBuiltModel.Node(), HandBuiltModel.Block(LifetimeFragments.Return(marker)), type, isValueTask: false),
            "function" => new LocalFunctionStatement(
                new Method("Local", type, [], new MemberModifiers()) { Body = HandBuiltModel.Block(LifetimeFragments.Return(marker)) }, []),
            _ => new AsyncExpression(HandBuiltModel.Node(), marker, type, isLift: false),
        };
        var root = HandBuiltModel.Block(wrapper as Statement ?? LifetimeFragments.Run((Expression)wrapper));

        var nodes = AsyncCallGraph.OwnNodes(root).ToList();

        Assert.Contains(nodes, node => ReferenceEquals(node, wrapper));
        Assert.Equal(evaluatedHere, nodes.Exists(node => ReferenceEquals(node, marker)));
    }

    /// <summary>
    /// <c>holder.Size = 1</c> calls only the setter: the receiver is read, the target itself is not.
    /// <c>holder.Size ??= 1</c> reads the target before it may write it.
    /// </summary>
    [Theory]
    [Trait("Tier", "1")]
    [InlineData(false)]
    [InlineData(true)]
    public void ASimpleAssignmentEvaluatesItsTargetsReceiverButNotItsTarget(bool coalescing)
    {
        var built = new HandBuiltModel();
        var type = built.Type("Int32");
        var receiver = LifetimeFragments.Ref(new LocalVariable("holder", HandBuiltModel.Class("Holder")));
        var target = new MemberAccessExpression(HandBuiltModel.Node(), receiver, "Size", type);
        var value = HandBuiltModel.Literal(type, 1);
        var assignment = new AssignmentExpression(HandBuiltModel.Node(), target, value, type, coalescing);

        var children = AsyncCallGraph.EvaluatedChildren(assignment).ToList();

        Assert.Collection(
            children,
            first => Assert.Same(coalescing ? target : receiver, first),
            second => Assert.Same(value, second));
    }

    /// <summary>
    /// A declared-async member already returns its task to every caller, which holds it as a value, so
    /// suspension below it stops there.
    /// </summary>
    [Fact]
    [Trait("Tier", "1")]
    public void ADeclaredAsyncCallerAbsorbsTheSuspensionOfItsCallee()
    {
        var built = new HandBuiltModel();
        var result = built.Type("Int32");
        var dropping = new Method("Settle", result, [], new MemberModifiers());
        var declaredAsync = new Method("Fetch", result, [], new MemberModifiers { IsAsync = true });
        var syncCaller = new Method("Use", result, [], new MemberModifiers());
        built.Model.TaskDrops.RecordDrop(dropping);
        built.Model.TaskDrops.RecordCall(declaredAsync, dropping);
        built.Model.TaskDrops.RecordCall(syncCaller, declaredAsync);

        using var scope = AsyncPromotion.Enter(built.Model);

        Assert.True(AsyncPromotion.IsPromoted(dropping));
        Assert.True(AsyncPromotion.EmitsAsync(declaredAsync));
        Assert.False(AsyncPromotion.IsPromoted(declaredAsync));
        Assert.False(AsyncPromotion.IsPromoted(syncCaller));
    }

    /// <summary>
    /// A constructor whose own body drops a task suspends, though the frontend's drop record leaves
    /// constructors out. Every member whose suspension passes through it is marked as reached
    /// through a special member.
    /// </summary>
    [Fact]
    [Trait("Tier", "2")]
    public void AConstructorsOwnTaskDropMarksOnlyTheMembersReachingItThroughSpecial()
    {
        var f = new LifetimeFragments();
        var widget = HandBuiltModel.Class("Widget");
        var constructor = new Constructor(widget.Name, widget, [], default)
        {
            DeclaringType = widget,
            Body = HandBuiltModel.Block(LifetimeFragments.Run(LifetimeFragments.Drop(new LocalVariable("pending", f.Task)))),
        };
        widget.ConstructorsList.Add(constructor);
        var factory = HandBuiltModel.Class("Factory");
        var make = new Method("Make", widget, [], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = factory,
            Body = HandBuiltModel.Block(LifetimeFragments.Return(new NewExpression(HandBuiltModel.Node(), widget, [], constructor, [], []))),
        };
        var outer = new Method("Outer", f.Void, [], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = factory,
            Body = HandBuiltModel.Block(LifetimeFragments.Run(f.Call(make))),
        };
        var plain = new Method("Plain", f.Void, [], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = factory,
            Body = HandBuiltModel.Block(LifetimeFragments.Run(f.Call(f.Risky))),
        };
        factory.MethodsList.AddRange([make, outer, plain]);
        f.AddSourceTypes(widget, factory);
        f.Model.Model.TaskDrops.RecordDrop(f.Risky);
        f.Model.Model.TaskDrops.RecordCall(outer, make);
        f.Model.Model.TaskDrops.RecordCall(plain, f.Risky);

        using var promotion = AsyncPromotion.Enter(f.Model.Model);

        Assert.True(AsyncPromotion.HasSpecialMembers);
        Assert.True(AsyncPromotion.ThroughSpecial(constructor));
        Assert.True(AsyncPromotion.IsPromoted(make));
        Assert.True(AsyncPromotion.ThroughSpecial(make));
        Assert.True(AsyncPromotion.IsPromoted(outer));
        Assert.True(AsyncPromotion.ThroughSpecial(outer));
        Assert.True(AsyncPromotion.IsPromoted(plain));
        Assert.False(AsyncPromotion.ThroughSpecial(plain));
        Assert.False(AsyncPromotion.ThroughSpecial(f.Risky));
    }

    /// <summary>
    /// A member that holds a task completes it before it returns (structured-concurrency 7.3) and stays synchronous, so a
    /// synchronous delegate, a static initializer or a property pattern may still reach it. An async block has no such caller.
    /// </summary>
    [Theory]
    [Trait("Tier", "2")]
    [InlineData("late")]
    [InlineData("deconstructed")]
    [InlineData("parameter")]
    [InlineData("handed on, then replaced")]
    public void AFollowedTaskHolderIsCompletedInPlaceByAMemberAndAwaitedByAnAsyncBlock(string holder)
    {
        var f = new LifetimeFragments();
        var widget = HandBuiltModel.Class("Widget");
        var start = new Method("Start", f.Task, [], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        var taken = new Parameter("p", f.Task);
        var constructor = new Constructor(widget.Name, widget, [taken], default) { DeclaringType = widget, Body = body() };
        var method = f.Function("Use", body(), taken);
        var local = new Method("Inner", f.Void, [taken], new MemberModifiers()) { Body = body() };
        var block = new AsyncBlockExpression(HandBuiltModel.Node(), body(), f.Task, isValueTask: false);
        var outer = f.Function("Outer", HandBuiltModel.Block(new LocalFunctionStatement(local, []), LifetimeFragments.Declare(f.Local("b", f.Task), block)));
        widget.ConstructorsList.Add(constructor);
        widget.MethodsList.AddRange([method, outer]);
        f.AddSourceTypes(widget);

        using var promotion = AsyncPromotion.Enter(f.Model.Model);

        Assert.False(AsyncPromotion.IsPromoted(method));
        Assert.False(AsyncPromotion.IsPromoted(constructor));
        Assert.False(AsyncPromotion.IsPromoted(local));
        Assert.Equal(holder != "parameter", AsyncPromotion.EmitsAsync(block));
        var emitted = LifetimeFragments.EmittedMethod(method);
        Assert.Contains("finally", emitted, StringComparison.Ordinal);
        Assert.Contains("MistTasks.Complete(", emitted, StringComparison.Ordinal);
        Assert.DoesNotContain("await ", emitted, StringComparison.Ordinal);

        Block body()
        {
            var held = f.Local("t", f.Task);
            var stored = new AssignmentExpression(HandBuiltModel.Node(), LifetimeFragments.Ref(taken), f.Call(start), f.Task);
            var assigned = LifetimeFragments.Run(LifetimeFragments.Assign(held, f.Call(start)));
            return holder switch
            {
                "parameter" => HandBuiltModel.Block(LifetimeFragments.Run(stored)),
                "late" => HandBuiltModel.Block(LifetimeFragments.Declare(held, null), assigned),
                "deconstructed" => HandBuiltModel.Block(new TupleDeconstructionStatement([held, f.Local("n", f.Int32)], f.Tuple(f.Call(start), HandBuiltModel.Literal(f.Int32, 1)))),
                _ => HandBuiltModel.Block(LifetimeFragments.Declare(held, f.Call(start)), LifetimeFragments.Run(f.Call(f.Risky, LifetimeFragments.Ref(held))), assigned),
            };
        }
    }

    /// <summary>
    /// <c>remote?.Run();</c> as a statement in a sync body discards an optional task, which is
    /// completed where it stands. That await makes the body async, and so its callers.
    /// </summary>
    [Theory]
    [Trait("Tier", "2")]
    [InlineData(true)]
    [InlineData(false)]
    public void ADiscardedConditionalTaskCallPromotesItsSyncBodyAndItsCallers(bool conditional)
    {
        var built = new HandBuiltModel();
        var node = HandBuiltModel.Node();
        var unit = built.Type("Void");
        var remote = HandBuiltModel.Class("Remote");
        var task = new ConstructedType(new ClassType("Task<>", "Standard", new Scope(null), null, null), [built.Type("Int32")]);
        var run = new Method("Run", task, [], new MemberModifiers { IsAsync = true }) { DeclaringType = remote };
        var callType = conditional ? (MistType)new UnionType([unit, task]) : task;
        var receiver = HandBuiltModel.Literal(conditional ? new UnionType([unit, remote]) : remote);
        var access = new MemberAccessExpression(node, receiver, run.Name, callType, isConditional: conditional);
        var discarded = new InvocationExpression(node, access, [], callType, run, []) { InAsyncContext = false };
        var host = HandBuiltModel.Class("Host");
        var use = new Method("Use", unit, [], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = host,
            Body = HandBuiltModel.Block(LifetimeFragments.Run(discarded)),
        };
        var useCall = new InvocationExpression(node, new MethodReferenceExpression(node, use), [], unit, use, []);
        var outer = new Method("Outer", unit, [], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = host,
            Body = HandBuiltModel.Block(LifetimeFragments.Run(useCall)),
        };
        host.MethodsList.AddRange([use, outer]);
        var source = new CompilationUnit { SourcePath = "host.mist" };
        source.Types.AddRange([remote, host]);
        built.Model.AddSelfAssembly("probe").CompilationUnits.Add(source);

        using var promotion = AsyncPromotion.Enter(built.Model);

        Assert.Equal(conditional, AsyncPromotion.IsPromoted(use));
        Assert.Equal(conditional, AsyncPromotion.IsPromoted(outer));
        Assert.False(AsyncPromotion.HasSpecialMembers);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false)]
    [InlineData(true)]
    public void ASyncMethodAwaitsTheTaskItAskedForAndDiscarded(bool block)
    {
        var f = new LifetimeFragments();
        var seven = HandBuiltModel.Literal(f.Int32, 7);
        Expression discarded = block
            ? new AsyncBlockExpression(HandBuiltModel.Node(), HandBuiltModel.Block(LifetimeFragments.Return(seven)), f.Task, isValueTask: false)
            : new AsyncExpression(HandBuiltModel.Node(), f.Call(f.Peek), f.Task, isLift: true);
        var peek = Host(f, LifetimeFragments.Run(discarded), LifetimeFragments.Return(seven));

        using var promotion = AsyncPromotion.Enter(f.Model.Model);

        Assert.True(AsyncPromotion.IsPromoted(peek));
        Assert.Matches(@"finally\s*\{\s*await __e\d+;", LifetimeFragments.EmittedMethod(peek, peek.DeclaringType));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("discarded", "async () =>")]
    [InlineData("awaited", "async () =>")]
    [InlineData("none", "() =>")]
    public void AnAsyncBlockIsAnAsyncLambdaOnlyWhereItsOwnBodyAwaits(string kind, string lambda)
    {
        var f = new LifetimeFragments();
        var seven = HandBuiltModel.Literal(f.Int32, 7);
        Statement[] first = kind switch
        {
            "discarded" => [LifetimeFragments.Run(new AsyncExpression(HandBuiltModel.Node(), f.Call(f.Peek), f.Task, isLift: true))],
            "awaited" => [LifetimeFragments.Run(LifetimeFragments.Drop(new LocalVariable("pending", f.Task)))],
            _ => [],
        };
        var block = new AsyncBlockExpression(HandBuiltModel.Node(), HandBuiltModel.Block([.. first, LifetimeFragments.Return(seven)]), f.Task, isValueTask: false);
        var start = Host(f, LifetimeFragments.Return(block));

        using var promotion = AsyncPromotion.Enter(f.Model.Model);
        var emitted = LifetimeFragments.EmittedMethod(start, start.DeclaringType);

        Assert.False(AsyncPromotion.IsPromoted(start));
        Assert.Contains($"Task.Run({lambda}", emitted);
        Assert.Equal(kind != "none", emitted.Contains("await ", StringComparison.Ordinal));
    }

    private static Method Host(LifetimeFragments f, params Statement[] statements)
    {
        var host = HandBuiltModel.Class("Host");
        var method = new Method("Look", f.Int32, [], new MemberModifiers { IsStatic = true }) { DeclaringType = host, Body = HandBuiltModel.Block(statements) };
        host.MethodsList.Add(method);
        f.AddSourceTypes(host);
        return method;
    }
}