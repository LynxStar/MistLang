using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class StructAccessorLocalFunctionEmissionTests
{
    private readonly HandBuiltModel model = new();
    private readonly CSharpWriter writer = new();
    private readonly DiagnosticBag diagnostics = new();

    [Theory]
    [InlineData(true, "in")]
    [InlineData(false, "ref")]
    public void PropertyGetterThreadsItsStorageToTheLocalFunction(bool readonlyMember, string passing)
    {
        var owner = HandBuiltModel.Struct("Gauge");
        var read = Local("Peek", Integer, CloneFragments.Return(FieldOf(owner)));
        var property = new Property("Value", Integer, CloneFragments.Public)
        {
            DeclaringType = owner,
            Getter = new PropertyAccessor { Body = Returning(read) },
        };

        using var signatures = NoSignatures();
        PropertyEmitter.Emit(property, readonlyMember, false, writer, diagnostics, self: owner);

        var text = Emitted();
        Assert.Contains($"int Peek({passing} Gauge @this)", text);
        Assert.Contains("return @this.N;", text);
        Assert.Contains($"return Peek({passing} this);", text);
    }

    [Fact]
    public void BackingFieldReadsAndWritesUseTheirRespectiveReceiverLocations()
    {
        var owner = HandBuiltModel.Struct("Gauge");
        var getter = HandBuiltModel.Block();
        var setter = HandBuiltModel.Block();
        var property = new Property("Value", Integer, CloneFragments.Public)
        {
            DeclaringType = owner,
            UsesBackingField = true,
            Getter = new PropertyAccessor { Body = getter },
            Setter = new PropertyAccessor { Body = setter },
        };
        var read = Local("Peek", Integer, CloneFragments.Return(new BackingFieldReferenceExpression(HandBuiltModel.Node(), property)));
        var write = Local("Write", model.Type("Void"),
            Assign(new BackingFieldReferenceExpression(HandBuiltModel.Node(), property), Value()));
        getter.Statements = Returning(read).Statements;
        setter.Statements = [new LocalFunctionStatement(write, []), new ExpressionStatement(Call(write))];

        using var signatures = NoSignatures();
        PropertyEmitter.Emit(property, false, true, writer, diagnostics, self: owner);

        var text = Emitted();
        Assert.Contains("int Peek(in Gauge @this)", text);
        Assert.Contains("return @this.__Value_field;", text);
        Assert.Contains("return Peek(in this);", text);
        Assert.Contains("void Write(ref Gauge @this)", text);
        Assert.Contains("@this.__Value_field = value;", text);
        Assert.Contains("Write(ref this);", text);
    }

    [Fact]
    public void IndexerSetterThreadsTheSameLocationThroughNestedLocalFunctions()
    {
        var owner = HandBuiltModel.Struct("Gauge");
        var index = CloneFragments.Ref(new LocalVariable("index", Integer));
        var inner = Local("Inner", model.Type("Void"), Assign(FieldOf(owner), index));
        var outer = Local("Outer", model.Type("Void"),
            new LocalFunctionStatement(inner, []), new ExpressionStatement(Call(inner)));
        var read = Local("Peek", Integer, CloneFragments.Return(FieldOf(owner)));
        var indexer = new Indexer(Integer, [new Parameter("index", Integer)], CloneFragments.Public)
        {
            DeclaringType = owner,
            Getter = new PropertyAccessor { Body = Returning(read) },
            Setter = new PropertyAccessor
            {
                Body = HandBuiltModel.Block(new LocalFunctionStatement(outer, []), new ExpressionStatement(Call(outer))),
            },
        };

        using var signatures = NoSignatures();
        IndexerEmitter.Emit(indexer, false, true, writer, diagnostics);

        var text = Emitted();
        Assert.Contains("int Peek(in Gauge @this)", text);
        Assert.Contains("return Peek(in this);", text);
        Assert.Contains("void Outer(ref Gauge @this)", text);
        Assert.Contains("void Inner(ref Gauge @this)", text);
        Assert.Contains("@this.N = index;", text);
        Assert.Contains("Inner(ref @this);", text);
        Assert.Contains("Outer(ref this);", text);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReceiverFreeFunctionsInAnInstanceOrStaticAccessorRetainTheirSignature(bool isStatic)
    {
        var owner = HandBuiltModel.Struct("Gauge");
        var read = Local("Peek", Integer, CloneFragments.Return(HandBuiltModel.Literal(Integer, 6)));
        var property = new Property("Value", Integer, CloneFragments.Public with { IsStatic = isStatic })
        {
            DeclaringType = owner,
            Getter = new PropertyAccessor { Body = Returning(read) },
        };

        using var signatures = NoSignatures();
        PropertyEmitter.Emit(property, !isStatic, false, writer, diagnostics, self: owner);

        var text = Emitted();
        Assert.Contains("int Peek()", text);
        Assert.Contains("return Peek();", text);
        Assert.DoesNotContain("@this", text);
    }

    [Fact]
    public void ClassAccessorUsesTheOrdinaryCaptureAfterStructAccessorEmission()
    {
        var owner = HandBuiltModel.Struct("Gauge");
        var read = Local("Peek", Integer, CloneFragments.Return(FieldOf(owner)));
        var property = new Property("Value", Integer, CloneFragments.Public)
        {
            DeclaringType = owner,
            Getter = new PropertyAccessor { Body = Returning(read) },
        };
        var reference = HandBuiltModel.Class("GaugeClass");
        var classRead = Local("Read", Integer, CloneFragments.Return(FieldOf(reference)));
        var classProperty = new Property("Value", Integer, CloneFragments.Public)
        {
            DeclaringType = reference,
            Getter = new PropertyAccessor { Body = Returning(classRead) },
        };

        using var signatures = NoSignatures();
        PropertyEmitter.Emit(property, true, false, writer, diagnostics, self: owner);
        PropertyEmitter.Emit(classProperty, false, false, writer, diagnostics);

        var text = Emitted();
        Assert.Contains("int Peek(in Gauge @this)", text);
        Assert.Contains("int Read()", text);
        Assert.Contains("return this.N;", text);
        Assert.Contains("return Read();", text);
        Assert.Null(BodyEmitter.EnclosingType);
        Assert.Null(BodyEmitter.AccessorReceiverPassing);
    }

    [Theory]
    [InlineData(false, "a delegate cannot hold the receiver by reference")]
    [InlineData(true, "a lambda, async block or async lift cannot capture the receiver by reference")]
    public void ADeferredUseOfTheReceiverReportsOnceAtTheUse(bool lambda, string reason)
    {
        var owner = HandBuiltModel.Struct("Gauge");
        var read = Local("Peek", Integer, CloneFragments.Return(FieldOf(owner)));
        var node = HandBuiltModel.Node(23);
        var type = new FunctionType([], Integer);
        Expression deferred = lambda
            ? new LambdaExpression(node, [], new InvocationExpression(node, new MethodReferenceExpression(node, read), [], Integer, read, []), null, false, type)
            : new FunctionReferenceExpression(node, null, read, type);
        var body = HandBuiltModel.Block(new LocalFunctionStatement(read, []),
            new LocalDeclarationStatement(new LocalVariable("callback", type), deferred),
            CloneFragments.Return(HandBuiltModel.Literal(Integer, 6)));
        var property = new Property("Value", Integer, CloneFragments.Public)
        {
            DeclaringType = owner,
            Getter = new PropertyAccessor { Body = body },
        };

        using var signatures = NoSignatures();
        PropertyEmitter.Emit(property, true, false, writer, diagnostics, self: owner);

        var diagnostic = Assert.Single(diagnostics.ToImmutableArray());
        Assert.Equal(BackendDiagnostics.AccessorLocalReceiverUnavailable.Number, diagnostic.Number);
        Assert.Equal(23, Assert.IsType<SourceRange>(diagnostic.Location).Offset);
        Assert.Contains(reason, diagnostic.Message);
        Assert.EndsWith("The limit is this backend's, not the language's.", diagnostic.Message);
    }

    [Theory]
    [InlineData(false, true, true)]
    [InlineData(true, true, true)]
    [InlineData(false, true, false)]
    [InlineData(true, true, false)]
    [InlineData(false, false, true)]
    [InlineData(true, false, true)]
    public void ExpressionBodiedAccessorChecksReceiverCaptureInLambdaLocals(bool indexer, bool usesReceiver, bool called)
    {
        var owner = HandBuiltModel.Struct("Gauge");
        var result = usesReceiver ? (Expression)FieldOf(owner, 23) : HandBuiltModel.Literal(Integer, 6);
        var read = Local("Peek", Integer, CloneFragments.Return(result));
        var body = called
            ? Returning(read)
            : HandBuiltModel.Block(new LocalFunctionStatement(read, []), CloneFragments.Return(HandBuiltModel.Literal(Integer, 6)));
        var type = new FunctionType([], Integer);
        var lambda = new LambdaExpression(HandBuiltModel.Node(), [], null, body, false, type);
        var eval = new Method("Eval", Integer, [new Parameter("f", type)], CloneFragments.Public) { DeclaringType = owner };
        var accessor = new PropertyAccessor { ExpressionBody = CloneFragments.Call(eval, null, 0, lambda) };

        using var signatures = NoSignatures();
        if(indexer)
        {
            var member = new Indexer(Integer, [new Parameter("index", Integer)], CloneFragments.Public)
            {
                DeclaringType = owner,
                Getter = accessor,
            };
            IndexerEmitter.Emit(member, true, false, writer, diagnostics);
        }
        else
        {
            var member = new Property("Value", Integer, CloneFragments.Public)
            {
                DeclaringType = owner,
                Getter = accessor,
            };
            PropertyEmitter.Emit(member, true, false, writer, diagnostics, self: owner);
        }

        if(usesReceiver)
        {
            var diagnostic = Assert.Single(diagnostics.ToImmutableArray());
            Assert.Equal(BackendDiagnostics.AccessorLocalReceiverUnavailable.Number, diagnostic.Number);
            Assert.Equal(23, Assert.IsType<SourceRange>(diagnostic.Location).Offset);
            Assert.EndsWith("The limit is this backend's, not the language's.", diagnostic.Message);
        }
        else
        {
            var text = Emitted();
            Assert.Contains("int Peek()", text);
            Assert.Contains("return Peek();", text);
            Assert.DoesNotContain("@this", text);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ReturnedAsyncLiftRefusesOnlyReceiverDependentLocalCalls(bool usesReceiver)
    {
        var owner = HandBuiltModel.Struct("Gauge");
        var result = usesReceiver ? (Expression)FieldOf(owner) : HandBuiltModel.Literal(Integer, 6);
        var read = Local("Peek", Integer, CloneFragments.Return(result));
        var task = TaskOfInteger();
        var call = CloneFragments.Call(read, null, 23);
        var lift = new AsyncExpression(HandBuiltModel.Node(), call, task, isLift: true);
        var property = new Property("Value", task, CloneFragments.Public)
        {
            DeclaringType = owner,
            Getter = new PropertyAccessor
            {
                Body = HandBuiltModel.Block(new LocalFunctionStatement(read, []), CloneFragments.Return(lift)),
            },
        };

        using var signatures = NoSignatures();
        PropertyEmitter.Emit(property, true, false, writer, diagnostics, self: owner);

        if(usesReceiver)
        {
            var diagnostic = Assert.Single(diagnostics.ToImmutableArray());
            Assert.Equal(BackendDiagnostics.AccessorLocalReceiverUnavailable.Number, diagnostic.Number);
            Assert.Equal(23, Assert.IsType<SourceRange>(diagnostic.Location).Offset);
            Assert.Contains("async lift", diagnostic.Message);
            Assert.EndsWith("The limit is this backend's, not the language's.", diagnostic.Message);
        }
        else
        {
            Assert.Contains("return System.Threading.Tasks.Task.Run(() => Peek());", Emitted());
        }
    }

    [Fact]
    public void AsyncSuppressionDoesNotDeferAReceiverDependentLocalCall()
    {
        var owner = HandBuiltModel.Struct("Gauge");
        var task = TaskOfInteger();
        var field = new Field("Pending", task, OwnershipKind.Unrestricted, CloneFragments.Public) { DeclaringType = owner };
        var read = Local("Peek", task, CloneFragments.Return(new FieldReferenceExpression(HandBuiltModel.Node(), field)));
        var suppression = new AsyncExpression(HandBuiltModel.Node(), Call(read), task, isLift: false);
        var property = new Property("Value", task, CloneFragments.Public)
        {
            DeclaringType = owner,
            Getter = new PropertyAccessor
            {
                Body = HandBuiltModel.Block(new LocalFunctionStatement(read, []), CloneFragments.Return(suppression)),
            },
        };

        using var signatures = NoSignatures();
        PropertyEmitter.Emit(property, true, false, writer, diagnostics, self: owner);

        var text = Emitted();
        Assert.Contains("return @this.Pending;", text);
        Assert.Contains("return Peek(in this);", text);
        Assert.DoesNotContain("Task.Run", text);
    }

    [Fact]
    public void AnInheritedGetterCallsTheQualifiedMemberOfTheStructThatWroteIt()
    {
        var hold = new AbstractType("IHold", "Probe", null, null, null) { Modifiers = CloneFragments.Public };
        var slot = held(hold);
        var root = HandBuiltModel.Struct("Root");
        root.BaseAbstractTypes.Add(hold);
        var kept = held(root, hold);
        var again = HandBuiltModel.Struct("Again");
        again.BaseType = root;
        again.BaseAbstractTypes.Add(hold);
        _ = held(again);
        var read = Local("Peek", Integer, CloneFragments.Return(FieldOf(root)));
        var property = new Property("Value", Integer, CloneFragments.Public)
        {
            DeclaringType = root,
            Getter = new PropertyAccessor
            {
                Body = HandBuiltModel.Block(new LocalFunctionStatement(read, []), new ExpressionStatement(Call(read)), CloneFragments.Return(Call(slot))),
            },
        };

        using var signatures = NoSignatures();
        PropertyEmitter.Emit(property, true, false, writer, diagnostics, self: again);

        Assert.Contains($"return {QualifiedCall.HiddenName(kept)}();", Emitted());

        Method held(MemberType owner, IMistType? closing = null)
        {
            var method = new Method("Held", Integer, [], CloneFragments.Public)
            {
                DeclaringType = owner,
                ImplementedClosing = closing,
                Body = owner is AbstractType ? null : HandBuiltModel.Block(CloneFragments.Return(HandBuiltModel.Literal(Integer, 4L))),
            };
            owner.MethodsList.Add(method);
            return method;
        }
    }

    [Theory]
    [InlineData("getter")]
    [InlineData("setter")]
    [InlineData("indexer")]
    public void AnImplicitCallInAnAccessor_NamesTheQualifiedMember(string kind)
    {
        var hold = new AbstractType("IHold", "Probe", null, null, null) { Modifiers = CloneFragments.Public };
        var slot = new Method("Held", Integer, [], CloneFragments.Public) { DeclaringType = hold };
        var level = new Property("Level", Integer, CloneFragments.Public) { DeclaringType = hold, Getter = new PropertyAccessor() };
        hold.MethodsList.Add(slot);
        hold.PropertiesList.Add(level);
        var owner = HandBuiltModel.Struct("Gauge");
        owner.BaseAbstractTypes.Add(hold);
        var held = QualifiedFixture.Qualified(owner, hold, "Held", Integer);
        var filled = QualifiedFixture.QualifiedProperty(owner, hold, "Level", Integer);
        var body = HandBuiltModel.Block(
            new ExpressionStatement(Call(slot)), new ExpressionStatement(new PropertyReferenceExpression(HandBuiltModel.Node(), level)));
        var accessor = new PropertyAccessor { Body = body };

        using var signatures = NoSignatures();
        if(kind == "indexer")
        {
            var indexer = new Indexer(Integer, [new Parameter("index", Integer)], CloneFragments.Public) { DeclaringType = owner, Setter = accessor };
            IndexerEmitter.Emit(indexer, false, false, writer, diagnostics);
        }
        else
        {
            var property = new Property("Value", Integer, CloneFragments.Public)
            {
                DeclaringType = owner,
                Getter = kind == "getter" ? accessor : null,
                Setter = kind == "setter" ? accessor : null,
            };
            PropertyEmitter.Emit(property, false, false, writer, diagnostics, self: owner);
        }

        var text = Emitted();
        Assert.Contains($"{QualifiedCall.HiddenName(held)}();", text, StringComparison.Ordinal);
        Assert.Contains($"{QualifiedCall.HiddenName(filled)};", text, StringComparison.Ordinal);
        Assert.Null(BodyEmitter.ImplicitReceiver);
    }

    private IMistType TaskOfInteger()
    {
        var task = model.Type("Task<>");
        task.TypeParametersList.Add(new TypeParameter("T", 0, task.Scope, null));
        return model.Interner.GetOrCreateConstructedType(task, [Integer]);
    }

    private IMistType Integer => model.Type("Int32");

    private FieldReferenceExpression FieldOf(MemberType owner, int offset = 0)
    {
        var field = new Field("N", Integer, OwnershipKind.Unrestricted, CloneFragments.Public) { DeclaringType = owner };
        return new FieldReferenceExpression(HandBuiltModel.Node(offset), field);
    }

    private Expression Value()
    {
        return CloneFragments.Ref(new LocalVariable("value", Integer));
    }

    private ExpressionStatement Assign(Expression target, Expression value)
    {
        return new ExpressionStatement(new AssignmentExpression(HandBuiltModel.Node(), target, value, Integer));
    }

    private static Method Local(string name, IMistType result, params Statement[] statements)
    {
        return new Method(name, result, [], default) { Body = HandBuiltModel.Block(statements) };
    }

    private static Block Returning(Method function)
    {
        return HandBuiltModel.Block(new LocalFunctionStatement(function, []), CloneFragments.Return(Call(function)));
    }

    private static InvocationExpression Call(Method method)
    {
        return CloneFragments.Call(method, null, 0);
    }

    private static IDisposable NoSignatures()
    {
        return StructReceivers.Enter(new Signatures(new Dictionary<object, MemberSignature>(),
            new Dictionary<object, MemberSignature>(), new Dictionary<object, MemberSignature>()));
    }

    private string Emitted()
    {
        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString();
    }
}