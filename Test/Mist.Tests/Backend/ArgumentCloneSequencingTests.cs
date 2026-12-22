using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltModel;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class ArgumentCloneSequencingTests
{
    private readonly ClassType owner = Class("Program");
    private readonly ClassType box = OwnedClass("Box");
    private readonly StructType number = new("Int32", "Standard", null, null, null);

    [Fact]
    public void ThePlanEvaluatesWrittenCallsBeforeTheInsertedClone()
    {
        var read = Call("Read", number);
        var source = Call("FindBox", box);
        var clone = new CloneExpression(Node(), source);
        var bump = Call("Bump", number);
        var keep = Call("Keep", number, read, clone, bump);

        using var plan = UnitHoisting.Plan(keep);

        Assert.Collection(plan.Steps,
            step => Assert.Same(read, step.Expression),
            step => Assert.Same(source, step.Expression),
            step => Assert.Same(bump, step.Expression));
    }

    [Fact]
    public void ThePlanLeavesAnUnobservedCloneInItsArgument()
    {
        var clone = new CloneExpression(Node(), LocalBox());
        var keep = Call("Keep", number, Call("Read", number), clone, Literal(number, 1L));

        using var plan = UnitHoisting.Plan(keep);

        Assert.True(plan.IsEmpty);
    }

    [Fact]
    public void AnInlinePlanStartsAtTheSpreadThatALaterCloneReads()
    {
        var source = new SpreadSourceExpression(Node(), Call("Make", new TupleType([number, box])));
        var first = new MemberAccessExpression(Node(), source, "Item1", number);
        var clone = new CloneExpression(Node(), new MemberAccessExpression(Node(), new SpreadSourceReadExpression(Node(), source), "Item2", box));

        var plan = UnitHoisting.PlanInlineArguments([first, clone, Call("Bump", number)], null, null);

        Assert.Same(first, plan?.Anchor);
    }

    [Fact]
    public void TheEmitterReadsTheCloneSourceAfterTheWrittenCalls()
    {
        var snapshot = new LocalReferenceExpression(Node(), new LocalVariable("snapshot", number));
        var keep = Call("Keep", number, snapshot, Call("First", number),
            new CloneExpression(Node(), LocalBox()), Call("Second", number));
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        BodyEmitter.ResetTemporaries();
        BodyEmitter.EmitStatement(new ExpressionStatement(keep), writer, diagnostics);

        Assert.Empty(diagnostics.Admitted);
        Assert.Equal("""
            int __e1 = snapshot;
            int __e2 = First();
            int __e3 = Second();
            Keep(__e1, __e2, source.Clone(), __e3);
            """.ReplaceLineEndings("\n"), writer.ToString().ReplaceLineEndings("\n").TrimEnd());
    }

    [Fact]
    public void TheEmitterReadsACopyableFieldBeforeTheInsertedClone()
    {
        var first = Call("First", number);
        var clone = new CloneExpression(Node(), LocalBox());
        var field = new Field("State", number, default, new MemberModifiers { IsStatic = true }) { DeclaringType = owner };
        var state = new FieldReferenceExpression(Node(), field);
        var keep = Call("Keep", number, first, clone, state);

        using var plan = UnitHoisting.Plan(keep);

        Assert.Collection(plan.Steps,
            step => Assert.Same(first, step.Expression),
            step => Assert.Same(state, step.Expression));
        Assert.Equal("""
            int __e1 = First();
            int __e2 = Program.State;
            Keep(__e1, source.Clone(), __e2);
            """.ReplaceLineEndings("\n"), EmitCall(keep));
    }

    [Theory]
    [InlineData(ByRefDirection.Ref, "ref", "ref")]
    [InlineData(ByRefDirection.In, "ref readonly", "in")]
    public void ASequencedClonePreservesTheEscapeScopeOfARefArgument(ByRefDirection direction, string alias, string argument)
    {
        var modifiers = new MemberModifiers { IsStatic = true, IsRef = true, ReturnsReadonlyRef = direction == ByRefDirection.In };
        var get = new Method("Get", number, [], modifiers) { DeclaringType = owner };
        var location = new InvocationExpression(Node(), new MethodReferenceExpression(Node(), get), [], number, get, []);
        var keep = new Method("Keep", number,
            [new Parameter("copy", box), new Parameter("slot", number, new ParameterModifier(false, true, default, direction)),
                new Parameter("value", number)], modifiers)
        {
            DeclaringType = owner,
        };
        var call = new InvocationExpression(Node(), new MethodReferenceExpression(Node(), keep),
            [new CloneExpression(Node(), LocalBox()), location, Call("Bump", number)], number, keep, [box, number, number]);
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        BodyEmitter.ResetTemporaries();
        BodyEmitter.EmitStatement(new ReturnStatement(call, number, isRef: true), writer, diagnostics);

        Assert.Empty(diagnostics.Admitted);
        Assert.Equal($"""
            {alias} int __e1 = ref Get();
            int __e2 = Bump();
            return ref Keep(source.Clone(), {argument} __e1, __e2);
            """.ReplaceLineEndings("\n"), writer.ToString().ReplaceLineEndings("\n").TrimEnd());
    }

    [Theory]
    [InlineData(false, false, "ref Counter __e1 = ref Get();")]
    [InlineData(true, true, "ref readonly Counter __e1 = ref Get();")]
    [InlineData(true, false, "Counter __e1 = Get();")]
    public void ASequencedCloneCapturesTheReceiverBeforeTheArguments(bool readonlyRef, bool readonlyMethod, string capture)
    {
        var counter = new StructType("Counter", "P", null, null, null);
        var receiver = RefReceiver(counter, readonlyRef);
        var keep = new Method("Keep", number, [new Parameter("copy", box), new Parameter("value", number)],
            new MemberModifiers { IsReadonly = readonlyMethod })
        {
            DeclaringType = counter,
        };
        var member = new MemberAccessExpression(Node(), receiver, keep.Name, number);
        var call = new InvocationExpression(Node(), member, [new CloneExpression(Node(), LocalBox()), Call("Bump", number)],
            number, keep, [box, number]);
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        BodyEmitter.ResetTemporaries();
        BodyEmitter.EmitStatement(new ExpressionStatement(call), writer, diagnostics);

        Assert.Empty(diagnostics.Admitted);
        Assert.Equal($"""
            {capture}
            int __e2 = Bump();
            __e1.Keep(source.Clone(), __e2);
            """.ReplaceLineEndings("\n"), writer.ToString().ReplaceLineEndings("\n").TrimEnd());
    }

    [Theory]
    [InlineData(false, """
        Counter __e1 = view;
        int __e2 = Bump();
        __e1.Keep(source.Clone(), __e2);
        """)]
    [InlineData(true, """
        int __e1 = Bump();
        view.Keep(source.Clone(), __e1);
        """)]
    public void ASequencedCloneCopiesAReadonlyRefParameterOnlyForAMutableCall(bool readonlyMethod, string expected)
    {
        var counter = new StructType("Counter", "P", null, null, null);
        var parameter = new Parameter("view", counter, new ParameterModifier(false, true, default, ByRefDirection.In));
        var receiver = new LocalReferenceExpression(Node(), new LocalVariable(parameter.Name, counter) { IsRef = true, Parameter = parameter });
        var keep = new Method("Keep", number, [new Parameter("copy", box), new Parameter("value", number)],
            new MemberModifiers { IsReadonly = readonlyMethod })
        {
            DeclaringType = counter,
        };
        var member = new MemberAccessExpression(Node(), receiver, keep.Name, number);
        var call = new InvocationExpression(Node(), member, [new CloneExpression(Node(), LocalBox()), Call("Bump", number)],
            number, keep, [box, number]);

        Assert.Equal(expected.ReplaceLineEndings("\n"), EmitCall(call));
    }

    [Theory]
    [InlineData(true, "await Mark();", "__e1", "Standard.Void.Instance")]
    [InlineData(false, "int __e1 = await Mark();", "__e2", "__e1")]
    public void ASequencedCloneKeepsARefReceiverOnTheResumedSideOfAnAwait(bool unitResult, string suspension, string alias, string argument)
    {
        var counter = new StructType("Counter", "P", null, null, null);
        IMistType result = unitResult ? new HandBuiltModel().Type("Void") : number;
        var keep = new Method("Keep", number, [new Parameter("copy", box), new Parameter("value", result)], default)
        {
            DeclaringType = counter,
        };
        var member = new MemberAccessExpression(Node(), RefReceiver(counter, readonlyRef: false), keep.Name, number);
        var call = new InvocationExpression(Node(), member, [new CloneExpression(Node(), LocalBox()), Await("Mark", result)],
            number, keep, [box, result]);

        Assert.Equal($"""
            {suspension}
            ref Counter {alias} = ref Get();
            {alias}.Keep(source.Clone(), {argument});
            """.ReplaceLineEndings("\n"), EmitCall(call));
    }

    [Fact]
    public void ASequencedCloneSelectsTheRefReceiverAfterSuspensionAndBeforeLaterArguments()
    {
        var counter = new StructType("Counter", "P", null, null, null);
        var unit = new HandBuiltModel().Type("Void");
        var keep = new Method("Keep", number,
            [new Parameter("copy", box), new Parameter("marker", unit), new Parameter("later", number)], default)
        {
            DeclaringType = counter,
        };
        var member = new MemberAccessExpression(Node(), RefReceiver(counter, readonlyRef: false), keep.Name, number);
        var call = new InvocationExpression(Node(), member,
            [new CloneExpression(Node(), LocalBox()), Await("Mark", unit), Call("Later", number)], number, keep, [box, unit, number]);

        Assert.Equal("""
            await Mark();
            ref Counter __e1 = ref Get();
            int __e2 = Later();
            __e1.Keep(source.Clone(), Standard.Void.Instance, __e2);
            """.ReplaceLineEndings("\n"), EmitCall(call));
    }

    [Theory]
    [InlineData(true, "await Mark();", "__e2", "Standard.Void.Instance", "__e3")]
    [InlineData(false, "int __e2 = await Mark();", "__e3", "__e2", "__e4")]
    public void ASequencedCloneSelectsTheRefReceiverBeforeTheRestOfASuspendingArgument(
        bool unitResult, string suspension, string receiver, string marker, string later)
    {
        var counter = new StructType("Counter", "P", null, null, null);
        var unit = new HandBuiltModel().Type("Void");
        IMistType result = unitResult ? unit : number;
        var keep = new Method("Keep", number, [new Parameter("copy", box), new Parameter("later", number)], default)
        {
            DeclaringType = counter,
        };
        var member = new MemberAccessExpression(Node(), RefReceiver(counter, readonlyRef: false), keep.Name, number);
        var argument = Call("Later", number, Call("Before", number), Await("Mark", result), Call("After", unit));
        var call = new InvocationExpression(Node(), member, [new CloneExpression(Node(), LocalBox()), argument],
            number, keep, [box, number]);

        Assert.Equal($"""
            int __e1 = Before();
            {suspension}
            ref Counter {receiver} = ref Get();
            After();
            int {later} = Later(__e1, {marker}, Standard.Void.Instance);
            {receiver}.Keep(source.Clone(), {later});
            """.ReplaceLineEndings("\n"), EmitCall(call));
    }

    [Fact]
    public void AGuardedAwaitFinishesBeforeSelectingTheReceiverAndContinuingTheArgument()
    {
        var counter = new StructType("Counter", "P", null, null, null);
        var boolean = new StructType("Boolean", "Standard", null, null, null);
        var keep = new Method("Keep", number, [new Parameter("copy", box), new Parameter("later", number)], default)
        {
            DeclaringType = counter,
        };
        var member = new MemberAccessExpression(Node(), RefReceiver(counter, readonlyRef: false), keep.Name, number);
        var guarded = new BinaryExpression(Node(), Call("Enabled", boolean), BinaryOperatorKind.LogicalAnd, Await("Mark", boolean), boolean);
        var argument = Call("Later", number, guarded);
        var call = new InvocationExpression(Node(), member, [new CloneExpression(Node(), LocalBox()), argument],
            number, keep, [box, number]);

        Assert.Equal("""
            bool __e1 = Enabled() && await Mark();
            ref Counter __e2 = ref Get();
            int __e3 = Later(__e1);
            __e2.Keep(source.Clone(), __e3);
            """.ReplaceLineEndings("\n"), EmitCall(call));
    }

    private InvocationExpression Await(string name, IMistType result)
    {
        var task = new ClassType("Task<>", "Standard", new Scope(null), null, null);
        var parameter = new TypeParameter("T", 0, task.Scope, task);
        task.TypeParametersList.Add(parameter);
        var started = Call(name, new ConstructedType(task, [result]));
        var drop = new Method("Drop", parameter, [], new MemberModifiers { IsIntrinsic = true }) { DeclaringType = task };
        var access = new MemberAccessExpression(Node(), started, drop.Name, result);
        return new InvocationExpression(Node(), access, [], result, drop, []);
    }

    private static string EmitCall(InvocationExpression call)
    {
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        BodyEmitter.ResetTemporaries();
        BodyEmitter.EmitStatement(new ExpressionStatement(call), writer, diagnostics);

        Assert.Empty(diagnostics.Admitted);
        return writer.ToString().ReplaceLineEndings("\n").TrimEnd();
    }

    private InvocationExpression RefReceiver(StructType counter, bool readonlyRef)
    {
        var get = new Method("Get", counter, [], new MemberModifiers { IsStatic = true, IsRef = true, ReturnsReadonlyRef = readonlyRef })
        {
            DeclaringType = owner,
        };
        return new InvocationExpression(Node(), new MethodReferenceExpression(Node(), get), [], counter, get, []);
    }

    [Fact]
    public void AnInitializerRunsTheWrittenCallsAfterConstruction()
    {
        var keep = Call("Keep", number, new CloneExpression(Node(), LocalBox()), Call("Bump", number));

        Assert.Equal("Sink sink = new Sink() { Value = Keep(((((int)(Bump())) is var __e1) ? source.Clone() : default!), __e1) };",
            EmitInitializer(keep));
    }

    [Fact]
    public void AnInitializerKeepsTheCloneInsideTheOptionalCall()
    {
        var model = new HandBuiltModel();
        var unit = model.Type("Void");
        var optionalOwner = model.Interner.GetOrCreateUnionType([owner, unit]);
        var optionalNumber = model.Interner.GetOrCreateUnionType([number, unit]);
        var keeper = new LocalReferenceExpression(Node(), new LocalVariable("keeper", optionalOwner));
        var parameters = new List<Parameter> { new("copy", box), new("value", number) };
        var method = new Method("Keep", number, parameters, default) { DeclaringType = owner };
        var member = new MemberAccessExpression(Node(), keeper, method.Name, optionalNumber, isConditional: true);
        var keep = new InvocationExpression(Node(), member, [new CloneExpression(Node(), LocalBox()), Call("Bump", number)],
            optionalNumber, method, [box, number]);

        Assert.Equal("Sink sink = new Sink() { Value = keeper?.Keep(((((int)(Bump())) is var __e1) ? source.Clone() : default!), __e1) };",
            EmitInitializer(keep));
    }

    [Fact]
    public void AnInitializerKeepsTheCloneOnTheGuardedSide()
    {
        var boolean = new StructType("Boolean", "Standard", null, null, null);
        var keep = Call("Keep", boolean, new CloneExpression(Node(), LocalBox()), Call("Bump", number));
        var guard = new BinaryExpression(Node(), Call("Guard", boolean), BinaryOperatorKind.LogicalAnd, keep, boolean);

        Assert.Equal("Sink sink = new Sink() { Value = Guard() && Keep(((((int)(Bump())) is var __e1) ? source.Clone() : default!), __e1) };",
            EmitInitializer(guard));
    }

    [Theory]
    [InlineData(false, "base")]
    [InlineData(true, "this")]
    public void AConstructorChainEvaluatesItsWrittenCallsBeforeTheClone(bool sameType, string target)
    {
        var source = LocalBox();
        var chainedType = sameType ? owner : Class("Parent");
        if(!sameType)
        {
            owner.BaseType = chainedType;
        }

        var chained = new Constructor(chainedType.Name, chainedType,
            [new Parameter("first", number), new Parameter("copy", box), new Parameter("last", number)], default)
        {
            DeclaringType = chainedType,
        };
        var constructor = new Constructor(owner.Name, owner, [new Parameter("source", box)], default)
        {
            DeclaringType = owner,
            ChainedConstructor = chained,
            ChainKind = sameType ? ConstructorChainKind.This : ConstructorChainKind.Base,
            ChainParameterTypes = [number, box, number],
        };
        constructor.ChainArgumentsList.AddRange([Call("First", number), new CloneExpression(Node(), source), Call("Second", number)]);

        Assert.Contains($" : {target}(First(), ((((int)(Second())) is var __e1) ? source.Clone() : default!), __e1)",
            EmitConstructor(constructor), StringComparison.Ordinal);
    }

    [Fact]
    public void AConstructorChainPassesTheOriginalLocationFromARefReturningArgument()
    {
        var parent = Class("Parent");
        owner.BaseType = parent;
        var method = new Method("Bump", number, [], new MemberModifiers { IsStatic = true, IsRef = true }) { DeclaringType = owner };
        var bump = new InvocationExpression(Node(), new MethodReferenceExpression(Node(), method), [], number, method, []);
        var chained = new Constructor(parent.Name, parent,
            [new Parameter("copy", box), new Parameter("slot", number, new ParameterModifier(false, true, default, ByRefDirection.Ref))], default)
        {
            DeclaringType = parent,
        };
        var constructor = new Constructor(owner.Name, owner, [new Parameter("source", box)], default)
        {
            DeclaringType = owner,
            ChainedConstructor = chained,
            ChainKind = ConstructorChainKind.Base,
            ChainParameterTypes = [box, number],
        };
        constructor.ChainArgumentsList.AddRange([new CloneExpression(Node(), LocalBox()), bump]);

        var emission = EmitConstructor(constructor);

        Assert.Contains("MistIndexLocation<int>(ref Bump()) is var __e1) ? source.Clone()", emission, StringComparison.Ordinal);
        Assert.Contains("MistIndexLocation<int>.Reference(__e1)", emission, StringComparison.Ordinal);
    }

    [Fact]
    public void AConstructorChainKeepsTheLocationOfARefCallWithASequencedClone()
    {
        var parent = Class("Parent");
        owner.BaseType = parent;
        var get = new Method("Get", number, [new Parameter("copy", box), new Parameter("value", number)],
            new MemberModifiers { IsStatic = true, IsRef = true })
        {
            DeclaringType = owner,
        };
        var location = new InvocationExpression(Node(), new MethodReferenceExpression(Node(), get),
            [new CloneExpression(Node(), LocalBox()), Call("Bump", number)], number, get, [box, number]);
        var chained = new Constructor(parent.Name, parent,
            [new Parameter("slot", number, new ParameterModifier(false, true, default, ByRefDirection.Ref))], default)
        {
            DeclaringType = parent,
        };
        var constructor = new Constructor(owner.Name, owner, [new Parameter("source", box)], default)
        {
            DeclaringType = owner,
            ChainedConstructor = chained,
            ChainKind = ConstructorChainKind.Base,
            ChainParameterTypes = [number],
        };
        constructor.ChainArgumentsList.Add(location);

        Assert.Contains(" : base(ref Get(((((int)(Bump())) is var __e1) ? source.Clone() : default!), __e1))",
            EmitConstructor(constructor), StringComparison.Ordinal);
    }

    private string EmitConstructor(Constructor constructor)
    {
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        BodyEmitter.ResetTemporaries();
        IndexerLocations.Reset();
        ConstructorEmitter.Emit(constructor, owner, writer, diagnostics);
        IndexerLocations.Reset();

        Assert.Empty(diagnostics.Admitted);
        return writer.ToString();
    }

    private static string EmitInitializer(Expression value)
    {
        var entry = new ObjectInitializerAssignment(Node(), "Value", value, value.Type);
        var sink = Class("Sink");
        var creation = new NewExpression(Node(), sink, [], null, [entry], null);
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        BodyEmitter.ResetTemporaries();
        BodyEmitter.EmitStatement(new LocalDeclarationStatement(new LocalVariable("sink", sink), creation), writer, diagnostics);

        Assert.Empty(diagnostics.Admitted);
        return writer.ToString().TrimEnd();
    }

    private LocalReferenceExpression LocalBox()
    {
        return new LocalReferenceExpression(Node(), new LocalVariable("source", box));
    }

    private InvocationExpression Call(string name, IMistType result, params Expression[] arguments)
    {
        var types = arguments.Select(argument => argument.Type).ToArray();
        var parameters = types.Select((type, index) => new Parameter($"arg{index}", type)).ToList();
        var method = new Method(name, result, parameters, new MemberModifiers { IsStatic = true }) { DeclaringType = owner };
        return new InvocationExpression(Node(), new MethodReferenceExpression(Node(), method), arguments, result, method, types);
    }
}