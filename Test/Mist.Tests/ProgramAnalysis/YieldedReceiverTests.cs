using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class YieldedReceiverTests
{
    private readonly LifetimeFragments f = new();

    [Theory]
    [InlineData("method", false)]
    [InlineData("property", false)]
    [InlineData("indexer", false)]
    [InlineData("method", true)]
    [InlineData("property", true)]
    [InlineData("indexer", true)]
    public void OnlyALocationBindingKeepsTheReceiverOfARefReadPastTheInitializer(string kind, bool byRef)
    {
        var fresh = f.New(1, f.Shared);
        var modifiers = new MemberModifiers { IsRef = true };
        var property = new Property("Value", f.Int32, modifiers) { DeclaringType = f.Shared, Getter = new PropertyAccessor() };
        Expression read = kind switch
        {
            "property" => new MemberAccessExpression(HandBuiltModel.Node(), fresh, property.Name, f.Int32, member: new PropertyResult(property, f.Shared, [])),
            "indexer" => new IndexExpression(HandBuiltModel.Node(), fresh, HandBuiltModel.Literal(f.Int32, 0), f.Int32)
            {
                Indexer = new Indexer(f.Int32, [new Parameter("n", f.Int32)], modifiers) { DeclaringType = f.Shared, Getter = new PropertyAccessor() },
            },
            _ => CallOn(fresh, new Method("At", f.Int32, [], modifiers) { DeclaringType = f.Shared }),
        };
        var local = byRef ? Alias("r", f.Int32) : f.Local("copy", f.Int32);
        var plan = LocalLifetimes.Plan(HandBuiltModel.Block(Declare(local, read)));

        Assert.Equal([fresh], LentValues.Initializing(read));
        Assert.Equal(byRef ? ReceiverCarry.Scope : ReceiverCarry.None, plan.CarryOf(fresh));
        Assert.Null(plan.AnswerAt(read));
    }

    [Theory]
    [InlineData("made")]
    [InlineData("returned")]
    [InlineData("array")]
    [InlineData("propagated")]
    public void AFreshRelevantReceiverIsHeldUntilTheStatementEnds(string made)
    {
        var shapes = new ResultModel();
        var array = new ConstructedType(f.Model.Type("Array<,>"), [f.Shared]);
        Expression fresh = made switch
        {
            "returned" => f.Call(new Method("Share", f.Shared, [], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink }),
            "array" => new ArrayLiteralExpression(HandBuiltModel.Node(), f.Shared, [f.New(1, f.Shared)], array),
            "propagated" => shapes.Propagate(Ref(f.Local("made", shapes.Result(f.Shared, shapes.Text))), shapes.Result(shapes.Integer, shapes.Text)),
            _ => f.New(1, f.Shared),
        };
        var call = CallOn(fresh, new Method("Count", f.Int32, [], default) { DeclaringType = f.Shared });

        Assert.Equal([fresh], LentValues.Once(Run(call)));
        Assert.Equal([fresh], LentValues.Initializing(call));
    }

    [Theory]
    [InlineData("this", nameof(ReceiverReach.Whole))]
    [InlineData("wrapped this", nameof(ReceiverReach.Whole))]
    [InlineData("local", nameof(ReceiverReach.Whole))]
    [InlineData("own call", nameof(ReceiverReach.Whole))]
    [InlineData("this or another", nameof(ReceiverReach.Whole))]
    [InlineData("part", nameof(ReceiverReach.Part))]
    [InlineData("no body", nameof(ReceiverReach.Part))]
    [InlineData("another", nameof(ReceiverReach.None))]
    public void ARelevantReceiverIsHeldUntilTheCallAnswersAndTheAnswerMayTakeIt(string returned, string reach)
    {
        var self = new ThisExpression(HandBuiltModel.Node(), f.Shared);
        var alias = f.Local("me", f.Shared);
        Expression value = returned switch
        {
            "wrapped this" => new ResultConstructionExpression(HandBuiltModel.Node(), self, new ResultModel().Result(f.Shared, f.Int32), ResultCase.Success),
            "part" => Ref(new Field("Part", f.Shared, default, default) { DeclaringType = f.Shared }),
            "own call" => CallOn(self, Answering("Inner", Return(self))),
            "local" => Ref(alias),
            "another" => f.New(2, f.Shared),
            _ => self,
        };
        var made = f.New(1, f.Shared);
        var method = returned switch
        {
            "no body" => new Method("Next", f.Shared, [], default) { DeclaringType = f.Shared },
            "local" => Answering("Next", Declare(alias, self), Return(value)),
            "this or another" => Answering("Next", Return(f.New(2, f.Shared)), Return(value)),
            _ => Answering("Next", Return(value)),
        };
        var call = CallOn(made, method);

        Assert.Equal([made], LentValues.HeldReceiver(call));
        var (at, answer) = Assert.Single(YieldedReceivers.In(Run(call)));
        Assert.Same(call, at);
        Assert.Equal([made], answer.Receivers);
        Assert.Equal(reach, answer.Reach.ToString());
    }

    [Fact]
    public void ANamedReceiverIsNeverTakenByAnAnswer()
    {
        var call = CallOn(Ref(f.Local("shared", f.Shared)), Answering("Next", Return(new ThisExpression(HandBuiltModel.Node(), f.Shared))));

        Assert.Empty(YieldedReceivers.In(Run(call)));
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void AnElementReadHoldsTheWholeAcrossAPropagatingIndexAndTakesItWhereNoLongerUseDoes(bool used, bool propagates)
    {
        var shapes = new ResultModel();
        var outcome = shapes.Result(shapes.Integer, shapes.Text);
        Expression index = propagates ? shapes.Propagate(Ref(f.Local("outcome", outcome)), outcome) : HandBuiltModel.Literal(f.Int32, 0);
        var made = f.New(1, f.Shared);
        var element = new IndexExpression(HandBuiltModel.Node(), made, index, f.Shared);
        Expression use = used ? CallOn(element, new Method("Count", f.Int32, [], default) { DeclaringType = f.Shared }) : element;

        Assert.Equal(used || propagates ? [made] : [], LentValues.HeldReceiver(use));
        Assert.Equal(used || !propagates ? [] : [element], YieldedReceivers.In(Run(use)).Select(found => found.At));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnArrayOfLinearElementsReadAsAReceiverIsHeldOnlyWhereItIsFresh(bool fresh)
    {
        var type = new ConstructedType(f.Model.Type("Array<,>"), [f.Token]);
        Expression array = fresh ? new ArrayLiteralExpression(HandBuiltModel.Node(), f.Token, [f.New(1), f.New(2)], type) : Ref(f.Local("tokens", type));
        var length = new Property("Length", f.Int32, default) { Getter = new PropertyAccessor() };
        var read = new MemberAccessExpression(HandBuiltModel.Node(), array, length.Name, f.Int32, member: new PropertyResult(length, type, []));

        Assert.Equal(fresh ? [array] : [], LentValues.HeldReceiver(read));
        Assert.Equal(fresh ? [array] : [], LentValues.Initializing(read));
    }

    [Fact]
    public void AnElementReadTakesTheWholeWhereTheReadOverItHoldsNothing()
    {
        var shapes = new ResultModel();
        var outcome = shapes.Result(shapes.Integer, shapes.Text);
        var made = f.New(1, f.Shared);
        var element = new IndexExpression(HandBuiltModel.Node(), made, shapes.Propagate(Ref(f.Local("outcome", outcome)), outcome), f.Shared);
        var field = new Field("Part", f.Shared, default, default) { DeclaringType = f.Shared };
        var part = new MemberAccessExpression(HandBuiltModel.Node(), element, field.Name, f.Shared, member: new FieldResult(field, f.Shared, []));

        var (at, answer) = Assert.Single(YieldedReceivers.In(Run(part)));
        Assert.Same(element, at);
        Assert.Equal([made], answer.Receivers);
    }

    [Theory]
    [InlineData("method")]
    [InlineData("property")]
    [InlineData("indexer")]
    public void AnEscapingInterfaceAnswerNeedsAnIdentityCheck(string kind)
    {
        var fresh = f.New(1, f.Shared);
        var read = InterfaceAnswer(kind, fresh);
        var body = HandBuiltModel.Block(Declare(f.Local("kept", read.Type), read));

        var plan = LocalLifetimes.Plan(body);

        var answer = Assert.IsType<ReceiverAnswer>(plan.AnswerAt(read));
        Assert.Equal(ReceiverReach.Whole, answer.Reach);
        Assert.Equal([fresh], answer.Receivers);
        Assert.Same(read.Type, answer.Type);
    }

    [Theory]
    [InlineData("method", false)]
    [InlineData("method", true)]
    [InlineData("property", true)]
    [InlineData("indexer", true)]
    public void AnInterfaceAnswerUsedOnlyWithinTheStatementLeavesTheReceiverHeld(string kind, bool chained)
    {
        var fresh = f.New(1, f.Shared);
        var read = InterfaceAnswer(kind, fresh);
        var look = new Method("Look", f.Void, [], default) { DeclaringType = (AbstractType)read.Type };
        var statement = Run(chained ? CallOn(read, look) : read);

        Assert.Empty(YieldedReceivers.In(statement));
        Assert.Equal([fresh], LentValues.Once(statement));
    }

    [Theory]
    [InlineData("property")]
    [InlineData("indexer")]
    public void AWriteTargetMustRemainALocation(string kind)
    {
        var fresh = f.New(1, f.Shared);
        var target = InterfaceAnswer(kind, fresh);
        var statement = Run(new AssignmentExpression(HandBuiltModel.Node(), target, Ref(f.Local("other", target.Type)), target.Type));

        Assert.Empty(YieldedReceivers.In(statement));
        Assert.Equal([fresh], LentValues.Once(statement));
    }

    [Theory]
    [InlineData("ref argument")]
    [InlineData("ref local")]
    [InlineData("ref return")]
    [InlineData("tuple element argument")]
    public void AFieldUsedAsALocationIsNeverWrappedAsAnAnswer(string use)
    {
        var contract = new AbstractType("ILook", "Probe", null, null, null);
        var fresh = f.New(1, f.Shared);
        Expression whole = use == "tuple element argument" ? FieldOf(fresh, "Both", f.Model.Interner.GetOrCreateTupleType([contract, f.Int32])) : fresh;
        var part = FieldOf(whole, "Part", contract);
        Statement statement = use switch
        {
            "ref local" => Declare(Alias("r", contract), part),
            "ref return" => new ReturnStatement(part, contract, isRef: true),
            _ => Run(f.Call(new Method("Set", f.Void, [ByRef("p", contract)], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink }, part)),
        };

        Assert.Empty(YieldedReceivers.In(statement));
        Assert.Equal([fresh], LentValues.Once(statement));
    }

    [Theory]
    [InlineData("field", nameof(ReceiverCarry.Scope))]
    [InlineData("field through a call", nameof(ReceiverCarry.Scope))]
    [InlineData("stack-only view", nameof(ReceiverCarry.Scope))]
    [InlineData("argument by value", nameof(ReceiverCarry.None))]
    [InlineData("copy", nameof(ReceiverCarry.None))]
    public void AReceiverIsKeptForTheScopeOnlyWhereTheDeclaredLocalStillReachesIt(string initializer, string carry)
    {
        var fresh = f.New(1, f.Shared);
        var (local, value) = Reaching(initializer, fresh);

        var plan = LocalLifetimes.Plan(HandBuiltModel.Block(Declare(local, value)));

        Assert.Equal(carry, plan.CarryOf(fresh).ToString());
    }

    [Theory]
    [InlineData("returned directly")]
    [InlineData("returned through a local")]
    [InlineData("returned through two locals")]
    [InlineData("rebound")]
    public void AReceiverReachedFromBeyondItsScopeIsReleasedByNoScope(string leaves)
    {
        var fresh = f.New(1, f.Shared);
        var value = FieldOf(fresh, "V", f.Int32);
        var alias = Alias("r", f.Int32);
        var second = Alias("q", f.Int32);
        var body = leaves switch
        {
            "returned directly" => HandBuiltModel.Block(ReturnRef(value)),
            "returned through a local" => HandBuiltModel.Block(Declare(alias, value), ReturnRef(Ref(alias))),
            "returned through two locals" => HandBuiltModel.Block(Declare(alias, value), Declare(second, Ref(alias)), ReturnRef(Ref(second))),
            _ => HandBuiltModel.Block(Declare(alias, value), new RefRebindStatement(HandBuiltModel.Node(), Ref(second), Ref(alias))),
        };

        Assert.Equal(ReceiverCarry.Beyond, LocalLifetimes.Plan(body).CarryOf(fresh));
    }

    [Fact]
    public void AViewStoredBackIntoItsOwnLocalStaysInItsScope()
    {
        var fresh = f.New(1, f.Shared);
        var (local, value) = Reaching("stack-only view", fresh);
        var slice = CallOn(Ref(local), new Method("Slice", local.Type, [], default) { DeclaringType = (StructType)local.Type });
        var body = HandBuiltModel.Block(Declare(local, value), Run(Assign(local, slice)));

        Assert.Equal(ReceiverCarry.Scope, LocalLifetimes.Plan(body).CarryOf(fresh));
    }

    private (LocalVariable Local, Expression Value) Reaching(string initializer, Expression fresh)
    {
        var view = HandBuiltModel.Struct("View");
        view.Modifiers = new MemberModifiers { IsRef = true };
        var part = FieldOf(fresh, "V", f.Int32);
        return initializer switch
        {
            "field through a call" => (Alias("r", f.Int32), f.Call(RefReturning(ByRef("p", f.Int32)), part)),
            "argument by value" => (Alias("r", f.Int32), f.Call(RefReturning(new Parameter("n", f.Int32)), part)),
            "stack-only view" => (f.Local("r", view), CallOn(fresh, new Method("All", view, [], default) { DeclaringType = f.Shared })),
            "copy" => (f.Local("r", f.Int32), part),
            _ => (Alias("r", f.Int32), part),
        };
    }

    private Method RefReturning(Parameter parameter)
    {
        return new Method("Pick", f.Int32, [parameter], new MemberModifiers { IsStatic = true, IsRef = true }) { DeclaringType = f.Sink };
    }

    private static MemberAccessExpression FieldOf(Expression whole, string name, IMistType type)
    {
        return new MemberAccessExpression(HandBuiltModel.Node(), whole, name, type, member: new FieldResult(new Field(name, type, default, default), whole.Type, []));
    }

    private static LocalVariable Alias(string name, IMistType type)
    {
        return new LocalVariable(name, type) { IsRef = true };
    }

    private static Parameter ByRef(string name, IMistType type)
    {
        return new Parameter(name, type, new ParameterModifier(IsReadonly: false, IsRef: true, OwnershipKind.Unrestricted));
    }

    private static ReturnStatement ReturnRef(Expression value)
    {
        return new ReturnStatement(value, value.Type, isRef: true);
    }

    private Expression InterfaceAnswer(string kind, Expression fresh)
    {
        var contract = new AbstractType("ILook", "Probe", null, null, null);
        var property = new Property("Up", contract, default) { DeclaringType = f.Shared, Getter = new PropertyAccessor(), Setter = new PropertyAccessor() };
        return kind switch
        {
            "property" => new MemberAccessExpression(HandBuiltModel.Node(), fresh, property.Name, contract, member: new PropertyResult(property, f.Shared, [])),
            "indexer" => new IndexExpression(HandBuiltModel.Node(), fresh, HandBuiltModel.Literal(f.Int32, 0), contract)
            {
                Indexer = new Indexer(contract, [new Parameter("n", f.Int32)], default) { DeclaringType = f.Shared, Getter = new PropertyAccessor(), Setter = new PropertyAccessor() },
            },
            _ => CallOn(fresh, new Method("Up", contract, [], default) { DeclaringType = f.Shared }),
        };
    }

    private Method Answering(string name, params Statement[] statements)
    {
        return new Method(name, f.Shared, [], default) { DeclaringType = f.Shared, Body = HandBuiltModel.Block(statements) };
    }

    private static InvocationExpression CallOn(Expression receiver, Method method)
    {
        var callee = new MemberAccessExpression(HandBuiltModel.Node(), receiver, method.Name, method.ReturnType);
        return new InvocationExpression(HandBuiltModel.Node(), callee, [], method.ReturnType, method, []);
    }
}