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
public sealed class ZeroedFactoryEmissionTests
{
    private readonly GenericDefaultShapes shapes = new();

    private readonly ProgramModelClass model = new();

    [Theory]
    [InlineData(false, "(__construct_T_0 ?? (() => new T()))()")]
    [InlineData(true, "(__construct_T_0 ?? ((__arg0_0) => T.__New(__arg0_0)))(7)")]
    public void ConstructionOfATypeParameter_ReplacesAFactoryAZeroedStructLeftNull(bool parameterized, string expected)
    {
        var parameter = Maker(parameterized ? [shapes.Integer] : []);

        Assert.Equal(expected, Emit(Creation(parameter, parameterized)));
    }

    [Fact]
    public void ConstructionInAClass_ReplacesANullAStructForwarded()
    {
        _ = Maker();
        var holder = Parameter(shapes.Type("Holder"));
        holder.ConstraintsList.Add(new ConstructorConstraint([]));

        Assert.Equal("(__construct_T_0 ?? (() => new T()))()", Emit(Creation(holder)));
    }

    [Fact]
    public void ConstructionInAProgramWhoseStructsKeepNoFactory_CallsTheFactoryAlone()
    {
        _ = shapes.Box(isStruct: true);
        var holder = Parameter(shapes.Type("Holder"));
        holder.ConstraintsList.Add(new ConstructorConstraint([]));

        Assert.Equal("__construct_T_0()", Emit(Creation(holder)));
    }

    [Fact]
    public void ArrayOfAStructKeepingAFactory_StaysZeroSoItsElementsEqualAnotherArrays()
    {
        var maker = Maker().DeclaringType!;

        Assert.Equal("new Probe.Maker<Pen>[2]", Emit(Array(Construct(maker, shapes.Type("Pen")))));
    }

    [Fact]
    public void ProductTakingADefaultWitness_IsBuiltByARegisteredFactory()
    {
        var parameter = Maker();
        _ = Close(parameter, Holding(Seven("Seven")));

        var (emitted, runtime) = EmitWithRuntime(Creation(parameter));

        Assert.Equal("(__construct_T_0 ?? MistFactory<System.Func<T>>.Supplied ?? (() => new T()))()", emitted);
        Assert.Contains(
            "if(type == typeof(System.Func<Probe.Holder<Seven>>))\n        {\n"
            + "            return (System.Func<Probe.Holder<Seven>>)(() => new Probe.Holder<Seven>(() => Seven.__CreateDefault()));",
            runtime, StringComparison.Ordinal);
    }

    [Fact]
    public void ProductReachedOnlyThroughAGenericCaller_IsRegisteredAsTheCallerClosesIt()
    {
        var parameter = Maker();
        var caller = shapes.Type("Caller");
        var held = Parameter(caller, defaultConstrained: true);
        _ = Close(parameter, Holding(held));
        _ = model.TypeInterner.GetOrCreateConstructedType(caller, [Seven("Seven")]);

        var (_, runtime) = EmitWithRuntime(Creation(parameter));

        Assert.Contains("if(type == typeof(System.Func<Probe.Holder<Seven>>))", runtime, StringComparison.Ordinal);
        Assert.DoesNotContain("__default_T", runtime, StringComparison.Ordinal);
    }

    [Fact]
    public void ClosingsTheRuntimeTypeDoesNotTellApart_AreRefusedRatherThanGuessed()
    {
        var parameter = Maker();
        var pen = shapes.Type("Pen");
        var holder = Holder();
        _ = Close(parameter, Construct(holder, pen));
        _ = Close(parameter, Construct(holder, new UnionType([pen, new StructType("Void", "Standard", new Scope(null), null, null)])));

        var (_, runtime) = EmitWithRuntime(Creation(parameter));

        _ = Assert.Single(runtime.Split('\n'), line => line.Contains("typeof(System.Func<", StringComparison.Ordinal));
        Assert.Contains("() => throw new System.InvalidOperationException(", runtime, StringComparison.Ordinal);
    }

    [Fact]
    public void ArrayOfAClosingTheRegistryRefuses_HoldsOneFactoryForEveryElementOfThatClosing()
    {
        var maker = Maker();
        var pen = shapes.Type("Pen");
        var holder = Holder();
        var plain = Close(maker, Construct(holder, pen));
        var optional = Close(maker, Construct(holder, Optional(pen)));
        HeldFactories.Reset();

        var emitted = new[] { plain, optional, plain }.Select(element => EmitWithRuntime(Array(element)).Emitted).ToList();

        Assert.StartsWith("MistArray.Stamp(new Probe.Maker<Probe.Holder<Pen>>[2], Probe.Maker<Probe.Holder<Pen>>.__FromParts("
            + "MistHeldFactory<System.Func<Probe.Holder<Pen>>>.Of(0, static __k => () => new Probe.Holder<Pen>(", emitted[0], StringComparison.Ordinal);
        Assert.Contains(".Of(1, static __k => ", emitted[1], StringComparison.Ordinal);
        Assert.Equal(emitted[0], emitted[2]);
        Assert.True(HeldFactories.Used);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ArrayOfAStructClosedOverARunTimeValue_HoldsAFactoryKeyedByTheValue(bool builds)
    {
        var parameter = builds ? Maker() : Keeper();
        var ring = shapes.Type("Ring", isStruct: true);
        var slot = new TypeParameter("N", 0, ring.Scope, ring) { IsDependent = true, Domain = shapes.Integer };
        ring.TypeParametersList.Add(slot);
        var initializer = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("n", shapes.Integer));
        var held = Construct(ring, new SlotCapture("n", shapes.Integer, shapes.Integer, initializer, 0).Value);
        var element = Close(parameter, builds ? Holding(held) : held);
        using var routes = SlotRoutes.Enter([slot]);
        HeldFactories.Reset();

        var (emitted, _) = EmitWithRuntime(Array(element));

        Assert.Contains(".Of((0, (int)(n)), static __k => () => ", emitted, StringComparison.Ordinal);
        Assert.Contains(".__CreateDefault(__k.Item2)", emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void ProductClosedOverAPrivateType_IsRegisteredByTheBodyThatNamesIt()
    {
        var parameter = Maker();
        var program = HandBuiltModel.Class("Program");
        var hidden = new StructType("Hidden", "Probe", new Scope(null), program, null)
        {
            Modifiers = new MemberModifiers { Accessibility = Accessibility.Private },
        };
        _ = Slot(hidden, "Y", shapes.Integer, HandBuiltModel.Literal(shapes.Integer, 9L));
        var closing = Close(parameter, Holding(hidden));
        var main = new Method("Main", shapes.Integer, [], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = program,
            Body = HandBuiltModel.Block(new ExpressionStatement(Array(closing))),
        };
        var writer = new CSharpWriter();

        using(Entered())
        {
            BodyEmitter.EmitMethodBody(main, main.Body, writer, new DiagnosticBag(), owner: program);
            Assert.True(ZeroedFactories.Used);
        }

        Assert.StartsWith(
            "MistFactory<System.Func<Probe.Holder<Hidden>>>.Ensure(() => new Probe.Holder<Hidden>(() => Hidden.__CreateDefault()));",
            writer.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void DefaultOfATypeParameter_ReplacesAWitnessAZeroedStructLeftNull()
    {
        var parameter = Keeper();
        _ = Close(parameter, shapes.String);

        var (emitted, runtime) = EmitWithRuntime(new DefaultExpression(HandBuiltModel.Node(), parameter));

        Assert.StartsWith("(__default_T ?? MistDefaultFactory<System.Func<T>>.Supplied ?? (() => default(T) ?? throw ", emitted, StringComparison.Ordinal);
        Assert.EndsWith("))()", emitted, StringComparison.Ordinal);
        Assert.Contains("return (System.Func<string>)(() => \"\");", runtime, StringComparison.Ordinal);
        Assert.DoesNotContain("class MistFactory", runtime, StringComparison.Ordinal);
    }

    [Fact]
    public void DefaultInAProgramWhoseStructsKeepNoWitness_CallsTheWitnessAlone()
    {
        _ = shapes.Box(isStruct: true);
        var held = Parameter(shapes.Type("Holder"), defaultConstrained: true);

        Assert.Equal("__default_T()", Emit(new DefaultExpression(HandBuiltModel.Node(), held)));
    }

    [Fact]
    public void ArrayOfAStructKeepingAWitness_StaysZeroSoItsElementsEqualAnotherArrays()
    {
        var keeper = Keeper().DeclaringType!;

        Assert.Equal("new Probe.Keeper<Pen>[2]", Emit(Array(Construct(keeper, shapes.Type("Pen")))));
    }

    [Fact]
    public void DefaultsTheRuntimeTypeDoesNotTellApart_AreRefusedRatherThanGuessed()
    {
        var parameter = Keeper();
        _ = Close(parameter, shapes.String);
        _ = Close(parameter, new UnionType([shapes.String, new StructType("Void", "Standard", new Scope(null), null, null)]));

        var (_, runtime) = EmitWithRuntime(new DefaultExpression(HandBuiltModel.Node(), parameter));

        _ = Assert.Single(runtime.Split('\n'), line => line.Contains("typeof(System.Func<", StringComparison.Ordinal));
        Assert.Contains("() => throw new System.InvalidOperationException(", runtime, StringComparison.Ordinal);
    }

    [Fact]
    public void DefaultClosedOverARunTimeValue_IsRefusedWhereTheValueCannotBeNamed()
    {
        var parameter = Keeper();
        var ring = shapes.Type("Ring", isStruct: true);
        ring.TypeParametersList.Add(new TypeParameter("N", 0, ring.Scope, ring) { IsDependent = true, Domain = shapes.Integer });
        var capture = new SlotCapture("n", shapes.Integer, shapes.Integer, HandBuiltModel.Literal(shapes.Integer, 5L), 0);
        _ = Close(parameter, Construct(ring, capture.Value));

        var (_, runtime) = EmitWithRuntime(new DefaultExpression(HandBuiltModel.Node(), parameter));

        var supplied = Assert.Single(runtime.Split('\n'), line => line.Contains("return (System.Func<", StringComparison.Ordinal));
        Assert.Contains("(() => throw new System.InvalidOperationException(", supplied, StringComparison.Ordinal);
    }

    [Fact]
    public void GenericTypeBuiltInItsOwnStaticStorage_TakesAFactoryFromTheConstraint()
    {
        var parameter = SelfBuilding();
        _ = Close(parameter, shapes.Type("Pen"));

        Assert.Equal("new Probe.Registry<T>((() => new T()))", EmitInStaticStorage(SelfCreation(parameter)).Emitted);
        Assert.Equal("new T()", EmitInStaticStorage(Creation(parameter)).Emitted);
    }

    [Fact]
    public void StaticStorageBuildingAProductThatTakesADefaultWitness_AsksTheRegistryFirst()
    {
        var parameter = SelfBuilding();
        _ = Close(parameter, Holding(Seven("Seven")));

        var (forwarded, runtime) = EmitInStaticStorage(SelfCreation(parameter));
        var (built, _) = EmitInStaticStorage(Creation(parameter));

        Assert.Equal("new Probe.Registry<T>((MistStaticFactory<System.Func<T>>.Supplied ?? (() => new T())))", forwarded);
        Assert.Equal("(MistStaticFactory<System.Func<T>>.Supplied ?? (() => new T()))()", built);
        Assert.Contains(
            "return (System.Func<Probe.Holder<Seven>>)(() => new Probe.Holder<Seven>(() => Seven.__CreateDefault()));",
            runtime, StringComparison.Ordinal);
    }

    [Fact]
    public void StaticStorageWhoseProductsTheRuntimeTypeDoesNotTellApart_KeepsTheConstraint()
    {
        var parameter = SelfBuilding();
        var pen = shapes.Type("Pen");
        var holder = Holder();
        _ = Close(parameter, Construct(holder, pen));
        _ = Close(parameter, Construct(holder, new UnionType([pen, new StructType("Void", "Standard", new Scope(null), null, null)])));

        var (_, runtime) = EmitInStaticStorage(Creation(parameter));

        Assert.Contains("class MistStaticFactory", runtime, StringComparison.Ordinal);
        Assert.DoesNotContain("typeof(System.Func<", runtime, StringComparison.Ordinal);
        Assert.DoesNotContain("throw", runtime, StringComparison.Ordinal);
    }

    [Fact]
    public void ProductHoldingALocalsValue_IsRefusedByTheRegistryThatCannotReadTheLocal()
    {
        var supplied = SuppliedForCaptured(new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("n", shapes.Integer)));

        Assert.Contains("(() => throw new System.InvalidOperationException(", supplied, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(Accessibility.Public, ">.__CreateDefault(Settings.Size)));")]
    [InlineData(Accessibility.Private, "=> throw new System.InvalidOperationException(")]
    public void ProductHoldingAStaticFieldsValue_IsBuiltWhereTheRegistryCanReadTheField(Accessibility accessibility, string expected)
    {
        var size = new Field("Size", shapes.Integer, OwnershipKind.Unrestricted, new MemberModifiers { IsStatic = true, Accessibility = accessibility })
        {
            DeclaringType = shapes.Type("Settings"),
        };

        Assert.Contains(expected, SuppliedForCaptured(new FieldReferenceExpression(HandBuiltModel.Node(), size)), StringComparison.Ordinal);
    }

    private string SuppliedForCaptured(Expression initializer)
    {
        var parameter = Maker();
        var ring = shapes.Type("Ring", isStruct: true);
        var slot = new TypeParameter("N", 0, ring.Scope, ring) { IsDependent = true, Domain = shapes.Integer };
        ring.TypeParametersList.Add(slot);
        var capture = new SlotCapture("N", shapes.Integer, shapes.Integer, initializer, 0);
        _ = Close(parameter, Holding(Construct(ring, capture.Value)));
        using var routes = SlotRoutes.Enter([slot]);

        var (_, runtime) = EmitWithRuntime(Creation(parameter));

        return Assert.Single(runtime.Split('\n'), line => line.Contains("return (System.Func<", StringComparison.Ordinal));
    }

    [Fact]
    public void GenericTypeDefaultingInItsOwnStaticStorage_AsksTheRegistryInsteadOfAnInstance()
    {
        var registry = shapes.Type("Registry");
        var parameter = Parameter(registry, defaultConstrained: true);
        registry.FieldsList.Add(new Field("Shared", registry, OwnershipKind.Unrestricted, new MemberModifiers { IsStatic = true })
        {
            Initializer = SelfCreation(parameter),
        });
        _ = Close(parameter, shapes.String);
        const string supplied = "(MistStaticDefaultFactory<System.Func<T>>.Supplied ?? (() => default(T) ?? throw ";

        var (forwarded, runtime) = EmitInStaticStorage(SelfCreation(parameter));
        var (defaulted, _) = EmitInStaticStorage(new DefaultExpression(HandBuiltModel.Node(), parameter));

        Assert.StartsWith($"new Probe.Registry<T>({supplied}", forwarded, StringComparison.Ordinal);
        Assert.StartsWith(supplied, defaulted, StringComparison.Ordinal);
        Assert.EndsWith("))()", defaulted, StringComparison.Ordinal);
        Assert.Contains("return (System.Func<string>)(() => \"\");", runtime, StringComparison.Ordinal);
    }

    [Fact]
    public void StaticDefaultsTheRuntimeTypeDoesNotTellApart_AreLeftToWhatCSharpSupplies()
    {
        var registry = shapes.Type("Registry");
        var parameter = Parameter(registry, defaultConstrained: true);
        registry.FieldsList.Add(new Field("Shared", parameter, OwnershipKind.Unrestricted, new MemberModifiers { IsStatic = true })
        {
            Initializer = new DefaultExpression(HandBuiltModel.Node(), parameter),
        });
        _ = Close(parameter, shapes.String);
        _ = Close(parameter, new UnionType([shapes.String, new StructType("Void", "Standard", new Scope(null), null, null)]));

        var (_, runtime) = EmitInStaticStorage(new DefaultExpression(HandBuiltModel.Node(), parameter));

        Assert.Contains("class MistStaticDefaultFactory", runtime, StringComparison.Ordinal);
        Assert.DoesNotContain("typeof(System.Func<", runtime, StringComparison.Ordinal);
    }

    [Fact]
    public void StaticDefaultsOfTwoTypesThatShareADelegate_AreKeyedByTheTypeHoldingThem()
    {
        var first = SelfDefaulting("Registry");
        _ = Close(first, shapes.String);
        _ = Close(SelfDefaulting("Other"), Optional(shapes.String));
        using var emitting = FieldReceiver.Holding(first.DeclaringType as ConcreteType ?? throw new InvalidOperationException(), "Registry<T>", []);

        var (emitted, runtime) = EmitInStaticStorage(new DefaultExpression(HandBuiltModel.Node(), first));

        Assert.StartsWith("(MistStaticDefaultFactory<System.Func<T>, Registry<T>>.Supplied ?? ", emitted, StringComparison.Ordinal);
        Assert.Contains(Supplying("Probe.Registry<string>", "\"\""), runtime, StringComparison.Ordinal);
        Assert.Contains(Supplying("Probe.Other<string>", "null"), runtime, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, "\"\"")]
    [InlineData(true, "null")]
    public void StaticDefaultsTheRuntimeTypeDoesNotTellApart_AreThoseOfTheOnlyClosingTheProgramReads(bool readsOptional, string value)
    {
        var parameter = SelfDefaulting("Registry");
        var plain = Close(parameter, shapes.String);
        var optional = Close(parameter, Optional(shapes.String));
        var program = shapes.Type("Program");
        program.MethodsList.Add(new Method("Main", shapes.Integer, [], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = program,
            Body = HandBuiltModel.Block(new ExpressionStatement(new TypeReferenceExpression(HandBuiltModel.Node(), readsOptional ? optional : plain))),
        });
        using var emitting = FieldReceiver.Holding(program, "Registry<T>", []);

        var (_, runtime) = EmitInStaticStorage(new DefaultExpression(HandBuiltModel.Node(), parameter));

        Assert.Contains(Supplying("Probe.Registry<string>", value), runtime, StringComparison.Ordinal);
    }

    private static string Supplying(string owner, string value)
    {
        return $"if(type == typeof(MistStaticDefaultFactory<System.Func<string>, {owner}>))\n        {{\n            return (System.Func<string>)(() => {value});";
    }

    private static UnionType Optional(IMistType type)
    {
        return new UnionType([type, new StructType("Void", "Standard", new Scope(null), null, null)]);
    }

    private TypeParameter SelfDefaulting(string name)
    {
        var registry = shapes.Type(name);
        var parameter = Parameter(registry, defaultConstrained: true);
        registry.FieldsList.Add(new Field("Shared", registry, OwnershipKind.Unrestricted, new MemberModifiers { IsStatic = true })
        {
            Initializer = SelfCreation(parameter),
        });
        return parameter;
    }

    private TypeParameter SelfBuilding()
    {
        var registry = shapes.Type("Registry");
        var parameter = Parameter(registry);
        parameter.ConstraintsList.Add(new ConstructorConstraint([]));
        registry.FieldsList.Add(new Field("Shared", registry, OwnershipKind.Unrestricted, new MemberModifiers { IsStatic = true })
        {
            Initializer = SelfCreation(parameter),
        });
        return parameter;
    }

    private static NewExpression SelfCreation(TypeParameter parameter)
    {
        return new NewExpression(HandBuiltModel.Node(), Construct(parameter.DeclaringType!, parameter), [], null, [], []);
    }

    private (string Emitted, string Runtime) EmitInStaticStorage(Expression expression)
    {
        using var native = ConstructorWitnesses.NativeScope();
        return EmitWithRuntime(expression);
    }

    private TypeParameter Keeper()
    {
        return Parameter(shapes.Type("Keeper", isStruct: true), defaultConstrained: true);
    }

    private TypeParameter Maker(params IMistType[] signature)
    {
        var parameter = Parameter(shapes.Type("Maker", isStruct: true));
        parameter.ConstraintsList.Add(new ConstructorConstraint([.. signature]));
        return parameter;
    }

    private ConstructedType Close(TypeParameter parameter, IMistType argument)
    {
        return model.TypeInterner.GetOrCreateConstructedType(parameter.DeclaringType!, [argument]);
    }

    private ConstructedType Holding(IMistType held)
    {
        return Construct(Holder(), held);
    }

    private ConcreteType Holder()
    {
        var holder = shapes.Type("Holder");
        _ = Slot(holder, "Value", Parameter(holder, defaultConstrained: true));
        return holder;
    }

    private ConcreteType Seven(string name)
    {
        var seven = shapes.Type(name, isStruct: true);
        _ = Slot(seven, "Y", shapes.Integer, HandBuiltModel.Literal(shapes.Integer, 7L));
        return seven;
    }

    private NewExpression Creation(TypeParameter parameter, bool parameterized = false)
    {
        return parameterized
            ? new NewExpression(HandBuiltModel.Node(), parameter, [HandBuiltModel.Literal(shapes.Integer, 7L)], null, [], [shapes.Integer])
            : new NewExpression(HandBuiltModel.Node(), parameter, [], null, [], []);
    }

    private ArrayCreationExpression Array(IMistType element)
    {
        return new ArrayCreationExpression(HandBuiltModel.Node(), element, HandBuiltModel.Literal(shapes.Integer, 2L), element);
    }

    private IDisposable? Entered()
    {
        var unit = new CompilationUnit { SourcePath = "hand-built.mist" };
        unit.Types.AddRange(shapes.Types.OfType<DeclaredType>());
        model.AddSelfAssembly("Probe").CompilationUnits.Add(unit);
        return ZeroedFactories.Enter(model);
    }

    private string Emit(Expression expression)
    {
        var writer = new CSharpWriter();

        using(Entered())
        using(StorageStamping.Enter(model))
        {
            BodyEmitter.EmitExpression(expression, writer, new DiagnosticBag());
        }

        return writer.ToString();
    }

    private (string Emitted, string Runtime) EmitWithRuntime(Expression expression)
    {
        var writer = new CSharpWriter();
        var runtime = new CSharpWriter();

        using(Entered())
        {
            BodyEmitter.EmitExpression(expression, writer, new DiagnosticBag());
            ZeroedFactories.Emit(runtime);
        }

        return (writer.ToString(), runtime.ToString().Replace("\r\n", "\n", StringComparison.Ordinal));
    }
}