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
    public void ArrayOfAZeroDefaultKeepingAFactory_IsFilledWithTheFactoryThatBuildsItsArgument()
    {
        var pen = shapes.Type("Pen");
        _ = Constructor(pen, shapes.Integer);

        Assert.Equal(
            "MistStamp.Array(new Probe.Maker<Pen>[2], Probe.Maker<Pen>.__CreateDefault((__arg0_0) => new Pen(__arg0_0)))",
            Emit(Creation(Construct(Maker(), pen))));
    }

    [Fact]
    public void ArrayOfAStructWithNoDefaultKeepingAFactory_FillsTheFactoryAndLeavesItsMembersZero()
    {
        var pen = shapes.Type("Pen");
        _ = Constructor(pen, shapes.Integer);
        var maker = Maker();
        _ = Slot(maker, "Seven", Seven());
        _ = Constructor(maker, shapes.Integer);

        Assert.Equal(
            "MistStamp.Array(new Probe.Maker<Pen>[2], Probe.Maker<Pen>.__FromParts("
            + "(__arg0_0) => new Pen(__arg0_0), default(Seven), default(Mist.Emission.CSharp.__StructInit)))",
            Emit(Creation(Construct(maker, pen))));
    }

    [Fact]
    public void ArrayInAGenericBody_ForwardsTheFactoryTheBodyHolds()
    {
        var (_, forwarded) = Factoried("Forward");

        Assert.Equal(
            "MistStamp.Array(new Probe.Maker<T>[2], Probe.Maker<T>.__CreateDefault(__construct_T_0))",
            Emit(Creation(Construct(Maker(), forwarded))));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ArrayInAnOperatorOfAGenericStruct_FillsWithoutReadingTheInstanceFactory(bool conversion)
    {
        var (owner, parameter) = GenericOwner();
        var operand = new Parameter("a", Construct(owner, parameter));
        var modifiers = new MemberModifiers { Accessibility = Accessibility.Public, IsStatic = true };
        var body = HandBuiltModel.Block(new ExpressionStatement(Creation(Construct(Maker(), parameter))));
        var writer = new CSharpWriter();

        using(StorageStamping.Enter(model))
        {
            if(conversion)
            {
                CastOperatorEmitter.Emit(new CastOperator(shapes.Integer, operand, isImplicit: true, modifiers) { DeclaringType = owner, Body = body }, writer, new DiagnosticBag());
            }
            else
            {
                OperatorEmitter.Emit(new Operator(OperatorKind.Minus, shapes.Integer, [operand], modifiers) { DeclaringType = owner, Body = body }, writer, new DiagnosticBag());
            }
        }

        Assert.Contains("Probe.Maker<T>.__CreateDefault((__arg0_0) => T.__New(__arg0_0))", writer.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ArrayInAnInstanceInitializer_IsFilledWhereTheInitializerStands(bool property)
    {
        var (owner, parameter) = GenericOwner();
        var creation = Creation(Construct(Maker(), parameter));
        var modifiers = new MemberModifiers { Accessibility = Accessibility.Public };
        var writer = new CSharpWriter();

        using(StorageStamping.Enter(model))
        {
            if(property)
            {
                var slot = new Property("Items", creation.Type, modifiers)
                {
                    DeclaringType = owner,
                    Getter = new PropertyAccessor { IsAuto = true },
                    Setter = new PropertyAccessor { IsAuto = true },
                    Initializer = creation,
                };
                PropertyEmitter.Emit(slot, false, false, writer, new DiagnosticBag());
            }
            else
            {
                var slot = new Field("Items", creation.Type, OwnershipKind.Unrestricted, modifiers) { DeclaringType = owner, Initializer = creation };
                FieldEmitter.Emit(slot, false, writer, new DiagnosticBag());
            }
        }

        Assert.Contains(
            "= MistStamp.Array(new Probe.Maker<T>[2], Probe.Maker<T>.__CreateDefault((__arg0_0) => T.__New(__arg0_0)));",
            writer.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void ArrayWhoseFactoryReadsADefaultWitness_StaysBareInAStaticScope()
    {
        var (creation, _) = WitnessedCreation();

        Assert.Equal(
            "MistStamp.Array(new Probe.Builder<Probe.Holder<T>>[2], "
            + "Probe.Builder<Probe.Holder<T>>.__CreateDefault(() => new Probe.Holder<T>(__default_T)))",
            Emit(creation));

        using var native = ConstructorWitnesses.NativeScope();

        Assert.Equal("new Probe.Builder<Probe.Holder<T>>[2]", Emit(creation));
    }

    [Fact]
    public void ArrayWhoseFactoryReadsADefaultWitness_CapturesItInAStructBody()
    {
        var (creation, owner) = WitnessedCreation();

        Assert.Equal(["T"], BodyEmitter.StructDefaultCaptures(creation, owner).Select(parameter => parameter.Name));
    }

    [Fact]
    public void ArrayOfAClosingOverUnknown_KeepsThePlainAllocation()
    {
        Assert.Equal("new dynamic[2]", Emit(Creation(Construct(Maker(), UnknownType.Instance))));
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

    private (ArrayCreationExpression Creation, StructType Owner) WitnessedCreation()
    {
        var owner = shapes.Type("Owner", isStruct: true);
        var parameter = Parameter(owner, defaultConstrained: true);
        var holder = shapes.Type("Holder");
        _ = Slot(holder, "Value", Parameter(holder, defaultConstrained: true));
        var builder = shapes.Type("Builder", isStruct: true);
        Parameter(builder).ConstraintsList.Add(new ConstructorConstraint([]));
        return (Creation(Construct(builder, Construct(holder, parameter))), (StructType)owner);
    }

    private (ConcreteType Owner, TypeParameter Parameter) GenericOwner()
    {
        var owner = shapes.Type("Owner", isStruct: true);
        var parameter = Parameter(owner);
        parameter.ConstraintsList.Add(new ConstructorConstraint([shapes.Integer]));
        return (owner, parameter);
    }

    private ConcreteType Maker()
    {
        var maker = shapes.Type("Maker", isStruct: true);
        Parameter(maker).ConstraintsList.Add(new ConstructorConstraint([shapes.Integer]));
        return maker;
    }

    private (Method Method, TypeParameter Parameter) Factoried(string name)
    {
        var (method, parameter) = StampableMethod(name);
        parameter.ConstraintsList.Add(new ConstructorConstraint([shapes.Integer]));
        return (method, parameter);
    }

    private ConcreteType Seven()
    {
        var seven = shapes.Type("Seven", isStruct: true);
        _ = Slot(seven, "Y", shapes.Integer, HandBuiltModel.Literal(shapes.Integer, 7L));
        return seven;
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