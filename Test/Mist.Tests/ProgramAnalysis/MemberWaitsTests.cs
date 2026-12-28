using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Construction.Binding;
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
using static Mist.Tests.Helpers.HandBuiltModel;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class MemberWaitsTests
{
    private readonly ClassType type = Class("Box");
    private readonly IMistType task = new LifetimeFragments().Task;

    private InvocationExpression Wait()
    {
        var drop = ((ClassType)((ConstructedType)task).Definition).MethodsList.Single(method => method.Name == "Drop");
        var access = new MemberAccessExpression(Node(), Literal(task), drop.Name, type);
        return new InvocationExpression(Node(), access, [], type, drop, []);
    }

    private Method Method(string name, params Expression[] expressions)
    {
        return new Method(name, type, [], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = type,
            Body = Block([.. expressions.Select(expression => new ExpressionStatement(expression))]),
        };
    }

    private static InvocationExpression Call(Method method, params IMistType[] arguments)
    {
        return new InvocationExpression(Node(), new MethodReferenceExpression(Node(), method, arguments), [], method.ReturnType, method, []);
    }

    private bool Waits(Expression expression)
    {
        var root = WaitMember.Of(Method("Use", expression));
        return MemberWaits.Analyze(new FlowGraphs(), [root]).Waits(root);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AConstructorStartingWorkPreventsPrivateCaptureEvenWithoutAWait(bool starts)
    {
        var work = new Method("Start", task, [], new MemberModifiers { IsAsync = starts });
        var constructor = new Constructor("Box", type, [], default) { DeclaringType = type, Body = Block(new ExpressionStatement(Call(work))) };
        var creation = new NewExpression(Node(), type, [], constructor, [], []);
        Assert.Equal(starts, ObjectMembers.Suspends(Method("Read", creation)));
    }

    [Theory]
    [InlineData("extension", true)]
    [InlineData("pattern", true)]
    [InlineData("discard", false)]
    public void ASelectedReferenceSurvivesOnlyAnArgumentWithoutAWait(string form, bool refused)
    {
        var frame = new FrameFragments();
        var receiver = new SwitchExpression(Node(), Literal(type), [.. new[] { "a", "b" }.Select(name =>
            new SwitchArm(Node(), new CatchAllPattern(Node(), type, null), null, FrameFragments.Ref(FrameFragments.Local(name, frame.Point))))], frame.Point);
        var property = new Property("Read", type, default) { Getter = new PropertyAccessor { ExpressionBody = Wait() } };
        Pattern test = form == "discard" ? new CatchAllPattern(Node(), type, null) : new TypeTestPattern(Node(), type, null);
        var part = new PropertySubpattern(Node(), property.Name, test, type, new PropertyResult(property, type, []));
        Expression argument = form == "extension"
            ? new ExtensionPropertyAccessExpression(Node(), Literal(type), property, "Carrier", type)
            : new IsPatternExpression(Node(), Literal(type), new PropertyPattern(Node(), type, [part]), type);
        var call = FrameFragments.Call(frame.ClrExtension(ByRefDirection.Ref), receiver, 0, argument);
        Assert.Equal(refused ? "a selection in a call that awaits" : null, ReferenceReceivers.Refused(call, FrameFragments.Run(call), null, new TaskDropRegistry()));
    }

    [Fact]
    public void ConstructionEntersTheBodyAndFollowsDelegation()
    {
        var target = new Constructor("Box", type, [], default) { DeclaringType = type, Body = Block(new ExpressionStatement(Wait())) };
        var chain = new Constructor("Box", type, [], default)
        {
            DeclaringType = type,
            Body = Block(),
            ChainKind = ConstructorChainKind.This,
            ChainedConstructor = target,
        };
        Assert.True(Waits(new NewExpression(Node(), type, [], chain, [], [])));
    }

    [Theory]
    [InlineData("binary")]
    [InlineData("unary")]
    [InlineData("compound")]
    [InlineData("explicit")]
    [InlineData("implicit")]
    public void SelectedOperatorBodyCanWait(string kind)
    {
        var body = Block(new ExpressionStatement(Wait()));
        var left = new LocalReferenceExpression(Node(), new LocalVariable("x", type));
        var right = Literal(type);
        var first = new Parameter("x", type);
        var binary = new Operator(OperatorKind.Plus, type, [first, new Parameter("y", type)], default) { Body = body };
        var unary = new Operator(OperatorKind.Minus, type, [first], default) { Body = body };
        var cast = new CastOperator(type, first, true, default) { Body = body };
        var selection = new ConversionFunction(cast, type, type);
        Expression expression = kind switch
        {
            "binary" => new BinaryExpression(Node(), left, BinaryOperatorKind.Add, right, type) { Operator = binary },
            "unary" => new UnaryExpression(Node(), UnaryOperatorKind.Negate, left, type) { Operator = unary },
            "compound" => new CompoundAssignmentExpression(Node(), left, BinaryOperatorKind.Add, right, type, binary, default),
            "explicit" => new CastExpression(Node(), left, type, [selection], type),
            _ => new ImplicitConversionExpression(Node(), left, type, [selection]),
        };
        Assert.True(Waits(expression));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ExtensionAccessUsesOnlyTheSelectedAccessor(bool getter)
    {
        var property = new Property("Reading", type, default)
        {
            Getter = new PropertyAccessor { ExpressionBody = getter ? Wait() : Literal(type) },
            Setter = new PropertyAccessor { ExpressionBody = getter ? Literal(type) : Wait() },
        };
        var access = new ExtensionPropertyAccessExpression(Node(), Literal(type), property, "Carrier", type);
        Assert.Equal(getter, Waits(access));
        Assert.Equal(!getter, Waits(new AssignmentExpression(Node(), access, Literal(type), type)));
    }

    [Fact]
    public void CollectionEntryWaitsEvenWhenConstructionDoesNot()
    {
        var add = new Method("Add", type, [new Parameter("item", type)], default) { Body = Block(new ExpressionStatement(Wait())) };
        var entry = new ObjectInitializerAssignment(Node(), null, Literal(type), type, add);
        Assert.False(Waits(new NewExpression(Node(), type, [], null, [], [])));
        Assert.True(Waits(new NewExpression(Node(), type, [], null, [entry], [])));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PatternGetterWaitsAtFirstDemandOnly(bool demand)
    {
        var property = new Property("Reading", type, default) { Getter = new() { ExpressionBody = Wait() } };
        Pattern test = demand ? new TypeTestPattern(Node(), type, null) : new CatchAllPattern(Node(), type, null);
        var part = new PropertySubpattern(Node(), "Reading", test, type, new PropertyResult(property, type, []));
        Assert.Equal(demand, Waits(new IsPatternExpression(Node(), Literal(type), new PropertyPattern(Node(), type, [part]), type)));
    }

    [Theory]
    [InlineData("count", false)]
    [InlineData("index", false)]
    [InlineData("slice", false)]
    [InlineData("count", true)]
    [InlineData("index", true)]
    [InlineData("slice", true)]
    public void CountIndexAndSliceAreIndependentEdges(string waiting, bool pattern)
    {
        Expression read(string edge)
        {
            return waiting == edge ? Wait() : Literal(type);
        }

        var count = new Property("Length", type, default) { Getter = new() { ExpressionBody = read("count") } };
        var index = new Indexer(type, [new Parameter("i", type)], default) { Getter = new() { ExpressionBody = read("index") } };
        var method = new Method("Slice", type, [new Parameter("start", type), new Parameter("length", type)], default)
        {
            Body = Block(new ReturnStatement(read("slice"), type)),
        };
        var counted = new CountedIndexer(index, type, count);
        var slice = new CountedSlice(count, null, method);
        if(pattern)
        {
            var item = new ListPatternElement(new TypeTestPattern(Node(), type, null), false, type);
            var rest = new ListPatternElement(new CatchAllPattern(Node(), type, new LocalVariable("rest", type)), true, type);
            var list = new ListPattern(Node(), [item, rest], type) { Reads = counted, Slice = slice };
            Assert.True(Waits(new IsPatternExpression(Node(), Literal(type), list, type)));
        }
        else
        {
            Assert.Equal(waiting != "slice", Waits(new IndexExpression(Node(), Literal(type), Literal(type), type) { FromEnd = counted }));
            Assert.Equal(waiting != "index", Waits(new IndexExpression(Node(), Literal(type), Literal(type), type) { Slice = slice }));
        }
    }

    [Fact]
    public void AWaitReachedThroughARefinedArgumentBelongsToTheUnderlyingCopy()
    {
        var target = Method("Read", Wait());
        target.TypeParametersList.Add(new TypeParameter("T", 0, type.Scope, null));
        var caller = WaitMember.Of(Method("Use", Call(target, Refined(type, "Checked"))));
        var plain = WaitMember.Of(target, TypeSubstitution.ForMethod(target, [type]));
        var other = WaitMember.Of(target, TypeSubstitution.ForMethod(target, [Class("Other")]));

        var waits = MemberWaits.Analyze(new FlowGraphs(), [caller]);

        Assert.True(waits.Waits(plain));
        Assert.False(waits.Waits(other));
    }

    [Fact]
    public void DifferentClosingsOfOneCallerReachDifferentImplementations()
    {
        var contract = new AbstractType("Read", "Probe", new Scope(null), null, null);
        var slot = new Method("Get", type, [], default) { DeclaringType = contract };
        contract.MethodsList.Add(slot);
        var quiet = Class("Quiet");
        foreach(var implementation in new[] { type, quiet })
        {
            implementation.BaseAbstractTypes.Add(contract);
            implementation.MethodsList.Add(new Method("Get", type, [], new MemberModifiers { Accessibility = Accessibility.Public })
            {
                DeclaringType = implementation,
                Body = implementation == quiet ? Block() : Block(new ExpressionStatement(Wait())),
            });
        }

        var parameter = new TypeParameter("T", 0, new Scope(null), null);
        var receiver = new MemberAccessExpression(Node(), Literal(parameter), "Get", type);
        var generic = Method("Read", new InvocationExpression(Node(), receiver, [], type, slot, []));
        generic.TypeParametersList.Add(parameter);
        var first = WaitMember.Of(Method("First", Call(generic, type)));
        var second = WaitMember.Of(Method("Second", Call(generic, quiet)));
        var waits = MemberWaits.Analyze(new FlowGraphs(), [first, second, WaitMember.Of(generic)]);
        Assert.True(waits.Waits(first));
        Assert.False(waits.Waits(second));
        Assert.False(waits.Waits(WaitMember.Of(generic)));
        Assert.True(waits.Waits(WaitMember.Of(generic, TypeSubstitution.ForMethod(generic, [type]))));
        Assert.False(waits.Waits(WaitMember.Of(generic, TypeSubstitution.ForMethod(generic, [quiet]))));
    }

    [Fact]
    public void RecursiveComponentDoesNotMakeItsOtherCalleesWait()
    {
        var first = Method("First");
        var leaf = Method("Leaf");
        var second = Method("Second", Call(first), Wait());
        first.Body!.Statements = [new ExpressionStatement(Call(leaf)), new ExpressionStatement(Call(second))];
        var waits = MemberWaits.Analyze(new FlowGraphs(), [WaitMember.Of(first)]);
        Assert.True(waits.Waits(WaitMember.Of(first)));
        Assert.True(waits.Waits(WaitMember.Of(second)));
        Assert.False(waits.Waits(WaitMember.Of(leaf)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void MakingAWaitingFunctionDoesNotWaitAndAllValuesOfItsTypeAgree(bool reference)
    {
        var shape = new FunctionType([], type);
        Expression slow = reference ? new FunctionReferenceExpression(Node(), null, Method("Slow", Wait()), shape)
            : new LambdaExpression(Node(), [], Wait(), null, false, shape);
        var quiet = new LambdaExpression(Node(), [], Literal(type), null, false, shape);
        var other = new FunctionType([type], type);
        var maker = WaitMember.Of(Method("Maker", slow, quiet));
        var caller = WaitMember.Of(Method("Caller", new InvocationExpression(Node(), Literal(shape), [], type, null, [])));
        var waits = MemberWaits.Analyze(new FlowGraphs(), [caller, maker]);
        Assert.True(waits.Waits(caller));
        Assert.False(waits.Waits(maker));
        Assert.True(waits.Waits(maker, quiet, shape));
        Assert.True(waits.Suspends(shape));
        Assert.False(waits.Suspends(other));
    }

    [Fact]
    public void ReassignmentChangesWhichCallWaitsWithoutChangingDelegateStorage()
    {
        var shape = new FunctionType([], type);
        var value = new LocalVariable("callback", shape);
        var slow = new LambdaExpression(Node(), [], Wait(), null, false, shape);
        var fast = new LambdaExpression(Node(), [], Literal(type), null, false, shape);
        LocalReferenceExpression read()
        {
            return new LocalReferenceExpression(Node(), value);
        }

        var first = new InvocationExpression(Node(), read(), [], type, null, []);
        var second = new InvocationExpression(Node(), read(), [], type, null, []);
        var method = Method("Use");
        method.Body!.Statements = [new LocalDeclarationStatement(value, slow), new ExpressionStatement(first),
            new ExpressionStatement(new AssignmentExpression(Node(), read(), fast, shape)), new ExpressionStatement(second)];
        var owner = WaitMember.Of(method);

        var waits = MemberWaits.Analyze(new FlowGraphs(), [owner]);

        Assert.True(waits.Suspends(owner, first, shape));
        Assert.False(waits.Suspends(owner, second, shape));
        Assert.True(waits.Suspends(shape));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public void AParameterCallFollowsTheInputAndReachableReplacements(bool passSlow, bool mayReplace)
    {
        var shape = new FunctionType([], type);
        var parameter = new Parameter("f", shape);
        var local = new LocalVariable("f", shape) { Parameter = parameter };
        var invoke = new InvocationExpression(Node(), new LocalReferenceExpression(Node(), local), [], type, null, []);
        var use = new Method("Apply", type, [parameter], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = type,
            Body = Block(new ReturnStatement(invoke, type)),
        };
        var slow = new LambdaExpression(Node(), [], Wait(), null, false, shape);
        var fast = new LambdaExpression(Node(), [], Literal(type), null, false, shape);
        var call = new InvocationExpression(Node(), new MethodReferenceExpression(Node(), use, []), [passSlow ? slow : fast], type, use, []);
        var caller = WaitMember.Of(Method("Caller", slow, call));
        if(mayReplace)
        {
            var replacement = new LambdaExpression(Node(), [], Wait(), null, false, shape);
            var assignment = new AssignmentExpression(Node(), new LocalReferenceExpression(Node(), local), replacement, shape);
            var branch = new IfStatement(new LifetimeFragments().Condition(), Block(new ExpressionStatement(assignment)), null);
            use.Body.Statements = [branch, new ReturnStatement(invoke, type)];
        }

        var waits = MemberWaits.Analyze(new FlowGraphs(), [caller]);

        Assert.Equal(passSlow || mayReplace, waits.Waits(caller));
        Assert.Equal(passSlow || mayReplace, waits.Waits(WaitMember.Of(use)));
    }

    [Fact]
    public void AsyncMethodAndFunctionHandBackTheirTasksAndLiftedWorkRunsSeparately()
    {
        var asyncMethod = new Method("Fetch", task, [], new MemberModifiers { IsAsync = true, IsStatic = true }) { Body = Block() };
        var shape = new FunctionType([], task);
        var lambda = new LambdaExpression(Node(), [], Wait(), null, false, shape) { IsAsync = true };
        var work = new AsyncExpression(Node(), Call(Method("Slow", Wait())), task, true);
        var caller = Method("Start");
        caller.Body!.Statements = [new ExpressionStatement(lambda), new ReturnStatement(work, task)];
        var member = WaitMember.Of(caller);
        var declared = WaitMember.Of(asyncMethod);
        var waits = MemberWaits.Analyze(new FlowGraphs(), [member, declared]);
        Assert.True(waits.Waits(declared));
        Assert.False(waits.CanWait(declared));
        Assert.False(waits.Suspends(declared));
        Assert.True(waits.Waits(member, lambda, shape));
        Assert.False(waits.Suspends(shape));
        Assert.True(waits.Waits(member, work, null));
        Assert.False(waits.Waits(member));
    }

    [Fact]
    public void ReturningATaskDoesNotWaitButKeepingItUntilExitDoes()
    {
        var fetch = new Method("Fetch", task, [], new MemberModifiers { IsStatic = true, IsAsync = true })
        {
            DeclaringType = type,
            Body = Block(),
        };
        var forward = new Method("Forward", task, [], default) { Body = Block(new ReturnStatement(Call(fetch), task)) };
        var keep = Method("Keep");
        keep.Body!.Statements = [new LocalDeclarationStatement(new LocalVariable("pending", task), Call(fetch))];
        var waits = MemberWaits.Analyze(new FlowGraphs(), [WaitMember.Of(keep), WaitMember.Of(forward)]);
        Assert.True(waits.Waits(WaitMember.Of(fetch)));
        Assert.False(waits.Waits(WaitMember.Of(forward)));
        Assert.True(waits.Waits(WaitMember.Of(keep)));
    }

    [Fact]
    public void CaughtFunctionRunsItsBodyWhileAnAsyncAdapterHandsBackATask()
    {
        var result = new ResultTypes(new ConstructedType(type, [type, type]), type, type);
        var sync = new LambdaExpression(Node(), [], Wait(), null, false, new FunctionType([], type));
        var deferred = new LambdaExpression(Node(), [], Wait(), null, false, new FunctionType([], task)) { IsAsync = true };
        var caught = new InvocationExpression(Node(), Literal(type), [sync], type, null, null) { CatchAdapter = new ClrCatchAdapter(result, false) };
        var adapted = new InvocationExpression(Node(), Literal(type), [deferred], task, null, null) { CatchAdapter = new ClrCatchAdapter(result, true) };
        var forward = new Method("Forward", task, [], default) { Body = Block(new ReturnStatement(adapted, task)) };
        Assert.True(Waits(caught));
        Assert.False(MemberWaits.Analyze(new FlowGraphs(), [WaitMember.Of(forward)]).Waits(WaitMember.Of(forward)));
    }

    [Fact]
    public void SelectedGetterCanWaitThroughAConstrainedProperty()
    {
        var contract = new AbstractType("Read", "Probe", new Scope(null), null, null);
        var slot = new Property("Value", type, default) { DeclaringType = contract, Getter = new() };
        contract.PropertiesList.Add(slot);
        type.BaseAbstractTypes.Add(contract);
        type.PropertiesList.Add(new Property("Value", type, new MemberModifiers { Accessibility = Accessibility.Public })
        {
            DeclaringType = type,
            Getter = new() { ExpressionBody = Wait() },
        });
        var parameter = new TypeParameter("T", 0, new Scope(null), null);
        var access = new MemberAccessExpression(Node(), Literal(parameter), "Value", type, member: new PropertyResult(slot, type, []));
        var read = Method("Read", access);
        read.TypeParametersList.Add(parameter);
        var closed = WaitMember.Of(read, TypeSubstitution.ForMethod(read, [type]));
        Assert.True(MemberWaits.Analyze(new FlowGraphs(), [closed]).Waits(closed));
    }

    [Fact]
    public void ARelevantParameterWaitsForItsClosedCleanupUnlessTheCallerKeepsTheTask()
    {
        var resource = Class("Resource");
        resource.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Relevant };
        resource.MethodsList.Add(new Method("Drop", task, [], default) { DeclaringType = resource, Body = Block() });
        var slot = new LifetimeFragments().Open();
        var method = Method("Use");
        method.TypeParametersList.Add(slot);
        method.ParametersList.Add(new Parameter("input", slot));
        var owned = WaitMember.Of(method, TypeSubstitution.ForMethod(method, [resource]));
        var incoming = WaitMember.Of(method, TypeSubstitution.ForMethod(method, [task]));
        var waits = MemberWaits.Analyze(new FlowGraphs(), [owned, incoming]);

        Assert.True(waits.Waits(owned));
        Assert.False(waits.Waits(incoming));
    }

    [Fact]
    public void AwaitingADropResultReachesCallersEvenWhenDropItselfReturnsImmediately()
    {
        var resource = Class("Resource");
        resource.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Linear };
        var drop = new Method("Drop", task, [], default) { DeclaringType = resource, Body = Block() };
        resource.MethodsList.Add(drop);
        var clean = Method("Clean");
        clean.Body!.Statements = [new LocalDeclarationStatement(new LocalVariable("resource", resource), new NewExpression(Node(), resource, [], null, [], []))];
        var caller = WaitMember.Of(Method("Caller", Call(clean)));
        var waits = MemberWaits.Analyze(new FlowGraphs(), [caller]);
        Assert.True(waits.Waits(caller));
        Assert.True(waits.Waits(WaitMember.Of(clean)));
        Assert.False(waits.Waits(WaitMember.Of(drop)));
    }
}