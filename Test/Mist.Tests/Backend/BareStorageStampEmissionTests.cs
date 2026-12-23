using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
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
using static Mist.Tests.Helpers.GenericDefaultShapes;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class BareStorageStampEmissionTests
{
    private readonly GenericDefaultShapes shapes = new();

    private readonly ProgramModelClass model = new();

    [Fact]
    public void ConcreteArrayOfANonZeroDefault_IsFilledWithThatDefault()
    {
        Assert.Equal("MistStamp.Array(new Seven[2], Seven.__CreateDefault())", Emit(Creation(Seven())));
    }

    [Fact]
    public void ConcreteArrayOfAZeroDefault_KeepsThePlainAllocation()
    {
        Assert.Equal("new Zero[2]", Emit(Creation(Zero())));
    }

    [Fact]
    public void StackallocOfANonZeroDefault_IsFilledWithThatDefault()
    {
        Assert.Equal("MistStamp.Span(stackalloc Seven[2], Seven.__CreateDefault())", Emit(Stackalloc(Seven())));
    }

    [Fact]
    public void StackallocOfAZeroDefault_KeepsThePlainAllocation()
    {
        Assert.Equal("stackalloc Zero[2]", Emit(Stackalloc(Zero())));
    }

    [Theory]
    [InlineData("UInt32")]
    [InlineData("Int64")]
    [InlineData("UInt64")]
    public void StackallocSizedByAWideValue_NarrowsTheSizeToInt(string size)
    {
        Assert.Equal("stackalloc Zero[(int)(n)]", Emit(Stackalloc(Zero(), Size(size))));
        Assert.Equal("MistStamp.Span(stackalloc Seven[(int)(n)], Seven.__CreateDefault())", Emit(Stackalloc(Seven(), Size(size))));
    }

    [Fact]
    public void StackallocSizedByAnInt_KeepsTheSize()
    {
        Assert.Equal("stackalloc Zero[n]", Emit(Stackalloc(Zero(), Size("Int32"))));
    }

    [Fact]
    public void ArraySizedByALong_KeepsTheSize()
    {
        Assert.Equal("new Zero[n]", Emit(Creation(Zero(), Size("Int64"))));
    }

    [Fact]
    public void GenericArrayUnderStampable_ReadsTheHolderRegisteredForEachClosingArgument()
    {
        var seven = Seven();
        var (blank, parameter) = StampableMethod("Blank");
        model.GenericCalls.Record(blank, [seven]);

        var (emitted, runtime) = EmitWithRuntime(Creation(parameter));

        Assert.Equal("MistStamp.Array(new T[2])", emitted);
        Assert.Contains("if(type == typeof(Seven))\n        {\n            return Seven.__CreateDefault();", runtime, StringComparison.Ordinal);
    }

    [Fact]
    public void NestedGenericStruct_StampsTheDefaultOfItsArgumentInsideIt()
    {
        var box = Construct(shapes.Box(isStruct: true), Seven());

        Assert.Equal(
            "MistStamp.Array(new Probe.Box<Seven>[2], Probe.Box<Seven>.__CreateDefault(() => Seven.__CreateDefault()))",
            Emit(Creation(box)));
    }

    [Fact]
    public void NestedGenericStructOfAZeroDefault_KeepsThePlainAllocation()
    {
        var box = Construct(shapes.Box(isStruct: true), Zero());

        Assert.Equal("new Probe.Box<Zero>[2]", Emit(Creation(box)));
    }

    [Fact]
    public void ForwardedConstruction_IsRegisteredThoughNoSourceNamesIt()
    {
        var seven = Seven();
        var boxDefinition = shapes.Box(isStruct: true);
        var (blank, blankParameter) = StampableMethod("Blank");
        var (outer, outerParameter) = StampableMethod("Outer");
        model.GenericCalls.Record(outer, [seven]);
        model.GenericCalls.Record(blank, [Construct(boxDefinition, outerParameter)]);

        var (_, runtime) = EmitWithRuntime(Creation(blankParameter));

        Assert.Contains("if(type == typeof(Probe.Box<Seven>))", runtime, StringComparison.Ordinal);
    }

    [Fact]
    public void TypeLevelStampableParameter_IsRegisteredFromItsClosedConstruction()
    {
        var cell = shapes.Type("Cell", isStruct: true);
        var parameter = Parameter(cell);
        parameter.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Stampable));
        _ = model.TypeInterner.GetOrCreateConstructedType(cell, [Seven()]);

        var (emitted, runtime) = EmitWithRuntime(Stackalloc(parameter));

        Assert.Equal("MistStamp.Span(stackalloc T[2])", emitted);
        Assert.Contains("if(type == typeof(Seven))", runtime, StringComparison.Ordinal);
    }

    [Fact]
    public void TupleOfANonZeroDefault_IsFilledElementByElementAtAnyNesting()
    {
        var (seven, zero) = (Seven(), Zero());

        Assert.Equal(
            "MistStamp.Array(new (Zero, (Seven, Zero))[2], (Zero.__CreateDefault(), (Seven.__CreateDefault(), Zero.__CreateDefault())))",
            Emit(Creation(new TupleType([zero, new TupleType([seven, zero])]))));
        Assert.Equal(
            "MistStamp.Span(stackalloc (Seven, Zero)[2], (Seven.__CreateDefault(), Zero.__CreateDefault()))",
            Emit(Stackalloc(new TupleType([seven, zero]))));
    }

    [Fact]
    public void TupleOfZeroDefaults_KeepsThePlainAllocation()
    {
        Assert.Equal("new (Zero, Zero)[2]", Emit(Creation(new TupleType([Zero(), Zero()]))));
    }

    [Fact]
    public void TupleOfANonZeroDefault_IsRegisteredAsAValueOfItsOwnType()
    {
        var (blank, parameter) = StampableMethod("Blank");
        model.GenericCalls.Record(blank, [new TupleType([Seven(), Zero()])]);

        var (_, runtime) = EmitWithRuntime(Creation(parameter));

        Assert.Contains(
            "if(type == typeof((Seven, Zero)))\n        {\n            return ((Seven, Zero))(Seven.__CreateDefault(), Zero.__CreateDefault());",
            runtime, StringComparison.Ordinal);
    }

    [Fact]
    public void OpenStructThatOnlyMentionsItsParameter_IsFilledWithTheDefaultTheBodyWrites()
    {
        var top = Construct(Top(), Parameter(shapes.Type("Bank")));

        var (array, runtime) = EmitWithRuntime(Creation(top));

        Assert.Equal("MistStamp.Array(new Probe.Top<T>[2], Probe.Top<T>.__CreateDefault())", array);
        Assert.DoesNotContain("Probe.Top", runtime, StringComparison.Ordinal);
        Assert.Equal("MistStamp.Span(stackalloc Probe.Top<T>[2], Probe.Top<T>.__CreateDefault())", Emit(Stackalloc(top)));
        Assert.Equal(
            "MistStamp.Array(new (Probe.Top<T>, Zero)[2], (Probe.Top<T>.__CreateDefault(), Zero.__CreateDefault()))",
            Emit(Creation(new TupleType([top, Zero()]))));
    }

    [Fact]
    public void OpenElementHoldingItsParameter_ReadsTheHolderForTheWholeValue()
    {
        var parameter = Parameter(shapes.Type("Bank"));
        var (top, box) = (Construct(Top(), parameter), Construct(shapes.Box(isStruct: true), parameter));

        Assert.Equal("MistStamp.Array(new Probe.Box<T>[2])", Emit(Creation(box)));
        Assert.Equal("MistStamp.Array(new (Probe.Top<T>, T)[2])", Emit(Creation(new TupleType([top, parameter]))));
    }

    [Fact]
    public void OpenStructOfAZeroDefault_KeepsThePlainAllocation()
    {
        var phantom = shapes.Type("Phantom", isStruct: true);
        _ = Parameter(phantom);
        _ = Slot(phantom, "Y", Intrinsic());

        Assert.Equal("new Probe.Phantom<T>[2]", Emit(Creation(Construct(phantom, Parameter(shapes.Type("Bank"))))));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void StorageInAStructsLambda_ReadsTheDefaultWitnessTheMethodCaptured(bool onStack)
    {
        var top = shapes.Type("Top", isStruct: true);
        _ = Parameter(top, defaultConstrained: true);
        _ = Slot(top, "N", shapes.Integer, HandBuiltModel.Literal(shapes.Integer, 7L));
        var host = Assert.IsType<StructType>(shapes.Type("Host", isStruct: true));
        var element = Construct(top, Parameter(host, defaultConstrained: true));
        Expression storage = onStack ? Stackalloc(element) : Creation(element);
        var function = new FunctionType([], storage.Type);
        var body = HandBuiltModel.Block(new LocalDeclarationStatement(
            new LocalVariable("f", function), new LambdaExpression(HandBuiltModel.Node(), [], storage, null, false, function)));

        Assert.Equal(["T"], BodyEmitter.StructDefaultCaptures(body, host).Select(parameter => parameter.Name));
    }

    [Fact]
    public void PrivateNestedStruct_IsRegisteredByTheBodyThatNamesIt()
    {
        var (emitted, _) = EmitHiddenBody(hidden => Creation(hidden));

        Assert.StartsWith("MistDefault<Hidden>.Ensure(() => Hidden.__CreateDefault());", emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void PrivateNestedStructRegistration_AsksForTheRuntimeThoughNothingIsAllocated()
    {
        var (emitted, used) = EmitHiddenBody(hidden => new DefaultExpression(HandBuiltModel.Node(), hidden));

        Assert.StartsWith("MistDefault<Hidden>.Ensure(() => Hidden.__CreateDefault());", emitted, StringComparison.Ordinal);
        Assert.True(used);
    }

    [Fact]
    public void ARegistrationInAStructsMethod_ReadsTheDefaultWitnessTheMethodCaptured()
    {
        var generic = shapes.Type("Generic");
        var parameter = Parameter(generic, defaultConstrained: true);
        var nested = new StructType("Nested", "Probe", new Scope(null), generic, null)
        {
            Modifiers = new MemberModifiers { Accessibility = Accessibility.Public },
        };
        _ = Slot(nested, "Held", parameter);
        _ = Slot(nested, "N", shapes.Integer, HandBuiltModel.Literal(shapes.Integer, 3L));
        var (blank, _) = StampableMethod("Blank");
        model.GenericCalls.Record(blank, [nested]);
        var read = new Method("Read", shapes.Integer, [], new MemberModifiers())
        {
            DeclaringType = nested,
            Body = HandBuiltModel.Block(new ExpressionStatement(new ThisExpression(HandBuiltModel.Node(), nested))),
        };
        var writer = new CSharpWriter();

        using(StorageStamping.Enter(model))
        {
            BodyEmitter.EmitMethodBody(read, read.Body, writer, new DiagnosticBag(), owner: nested);
        }

        var lines = writer.ToString().Split('\n', StringSplitOptions.TrimEntries);
        Assert.Contains("var ǀ__default_T = this.__default_T;", lines);
        Assert.Contains(lines, line => line.EndsWith(".__CreateDefault(ǀ__default_T));", StringComparison.Ordinal));
    }

    private (string Emitted, bool Used) EmitHiddenBody(Func<StructType, Expression> statement)
    {
        var program = HandBuiltModel.Class("Program");
        var hidden = new StructType("Hidden", "Probe", new Scope(null), program, null)
        {
            Modifiers = new MemberModifiers { Accessibility = Accessibility.Private },
        };
        _ = Slot(hidden, "Y", shapes.Integer, HandBuiltModel.Literal(shapes.Integer, 9L));
        var (blank, _) = StampableMethod("Blank");
        model.GenericCalls.Record(blank, [hidden]);
        var main = new Method("Main", shapes.Integer, [], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = program,
            Body = HandBuiltModel.Block(new ExpressionStatement(statement(hidden))),
        };
        var writer = new CSharpWriter();

        using(StorageStamping.Enter(model))
        {
            BodyEmitter.EmitMethodBody(main, main.Body, writer, new DiagnosticBag(), owner: program);
            return (writer.ToString(), StorageStamping.Used());
        }
    }

    private ConcreteType Seven()
    {
        var seven = shapes.Type("Seven", isStruct: true);
        _ = Slot(seven, "Y", shapes.Integer, HandBuiltModel.Literal(shapes.Integer, 7L));
        return seven;
    }

    private ConcreteType Top()
    {
        var top = shapes.Type("Top", isStruct: true);
        _ = Parameter(top);
        _ = Slot(top, "N", shapes.Integer, HandBuiltModel.Literal(shapes.Integer, 7L));
        return top;
    }

    private ConcreteType Zero()
    {
        var zero = shapes.Type("Zero", isStruct: true);
        _ = Slot(zero, "Y", Intrinsic());
        return zero;
    }

    private static StructType Intrinsic()
    {
        return new StructType("Int32", "Standard", new Scope(null), null, null)
        {
            Modifiers = new MemberModifiers { Accessibility = Accessibility.Public, IsIntrinsic = true },
        };
    }

    private (Method Method, TypeParameter Parameter) StampableMethod(string name)
    {
        var method = new Method(name, shapes.Integer, [], new MemberModifiers { IsStatic = true });
        var parameter = new TypeParameter("T", 0, new Scope(null), null) { DeclaringMethod = method };
        parameter.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Stampable));
        method.TypeParametersList.Add(parameter);
        return (method, parameter);
    }

    private ArrayCreationExpression Creation(IMistType element, Expression? size = null)
    {
        return new ArrayCreationExpression(HandBuiltModel.Node(), element, size ?? HandBuiltModel.Literal(shapes.Integer, 2L), element);
    }

    private StackallocExpression Stackalloc(IMistType element, Expression? size = null)
    {
        return new StackallocExpression(HandBuiltModel.Node(), element, size ?? HandBuiltModel.Literal(shapes.Integer, 2L), element);
    }

    private static LocalReferenceExpression Size(string type)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("n", new StructType(type, "Standard", new Scope(null), null, null)));
    }

    private string Emit(Expression expression)
    {
        return EmitWithRuntime(expression).Emitted;
    }

    private (string Emitted, string Runtime) EmitWithRuntime(Expression expression)
    {
        var writer = new CSharpWriter();
        var runtime = new CSharpWriter();

        using(StorageStamping.Enter(model))
        {
            BodyEmitter.EmitExpression(expression, writer, new DiagnosticBag());
            StorageStamping.Emit(runtime);
        }

        return (writer.ToString(), runtime.ToString().Replace("\r\n", "\n", StringComparison.Ordinal));
    }
}