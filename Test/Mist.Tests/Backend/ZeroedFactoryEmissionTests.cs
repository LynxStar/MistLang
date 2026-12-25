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
    public void ArrayOfAClosingTheRegistryRefuses_HoldsAMarkedFactory()
    {
        var maker = Maker();
        var pen = shapes.Type("Pen");
        var holder = Holder();
        var plain = Close(maker, Construct(holder, pen));
        var optional = Close(maker, Construct(holder, Optional(pen)));
        HeldFactories.Reset();

        var emitted = new[] { plain, optional }.Select(element => EmitWithRuntime(Array(element)).Emitted).ToList();

        Assert.StartsWith("MistArray.Stamp(new Probe.Maker<Probe.Holder<Pen>>[2], Probe.Maker<Probe.Holder<Pen>>.__FromParts("
            + "MistHeldFactory.Of<System.Func<Probe.Holder<Pen>>>(() => new Probe.Holder<Pen>(", emitted[0], StringComparison.Ordinal);
        Assert.Contains("MistHeldFactory.Of<System.Func<Probe.Holder<Pen>>>(", emitted[1], StringComparison.Ordinal);
        Assert.NotEqual(emitted[0], emitted[1]);
        Assert.True(HeldFactories.Used);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(true, false)]
    public void ArrayInsideAGenericBody_HoldsItsFactoryWhereTheClosingsOfTheBodyReachARefusedOne(bool forwards, bool refused)
    {
        var maker = Maker();
        var caller = shapes.Type("Caller");
        var passed = Parameter(caller, defaultConstrained: !forwards);

        if(forwards)
        {
            passed.ConstraintsList.Add(new ConstructorConstraint([]));
        }

        var holder = Holder();
        var element = Close(maker, forwards ? passed : Construct(holder, passed));

        foreach(var argument in new IMistType[] { shapes.String, Optional(shapes.String) }.Take(refused ? 2 : 1))
        {
            _ = model.TypeInterner.GetOrCreateConstructedType(caller, [forwards ? Construct(holder, argument) : argument]);
        }

        var (emitted, _) = EmitWithRuntime(Array(element));

        if(!refused)
        {
            Assert.Equal($"new {TypeNameEmitter.Emit(element)}[2]", emitted);
            return;
        }

        Assert.Contains(forwards
            ? "MistHeldFactory.Of<System.Func<T>>(() => (__construct_T_0 ?? MistFactory<System.Func<T>>.Supplied ?? (() => new T()))())"
            : "MistHeldFactory.Of<System.Func<Probe.Holder<T>>>(() => new Probe.Holder<T>(__default_T))", emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void ArrayInAnAbstractsBody_StaysZeroBecauseNoDefaultReachesIt()
    {
        var maker = Maker();
        var holder = Holder();
        var visit = new AbstractType("IVisit", "Probe", new Scope(null), null, null);
        var passed = new TypeParameter("T", 0, visit.Scope, visit);
        visit.TypeParametersList.Add(passed);
        passed.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Default));
        _ = model.TypeInterner.GetOrCreateConstructedType(visit, [shapes.String]);
        _ = model.TypeInterner.GetOrCreateConstructedType(visit, [Optional(shapes.String)]);
        _ = Close(maker, Construct(holder, shapes.String));
        _ = Close(maker, Construct(holder, Optional(shapes.String)));

        Assert.Equal("new Probe.Maker<Probe.Holder<T>>[2]", EmitWithRuntime(Array(Close(maker, Construct(holder, passed)))).Emitted);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ConstructorAStructAbsorbs_CopiesTheDefaultItsFactoryReads(bool absorbed)
    {
        var maker = Maker().DeclaringType!;
        var root = shapes.Type("Root", isStruct: true);
        _ = Parameter(root, defaultConstrained: true);
        var constructor = Constructor(root);
        var derived = shapes.Type("Derived", isStruct: true);
        var passed = Parameter(derived, "U", defaultConstrained: true);
        derived.BaseType = Construct(root, passed);
        var built = Construct(maker, Holding(absorbed ? passed : root.TypeParametersList[0]));
        var body = HandBuiltModel.Block(new ExpressionStatement(new NewExpression(HandBuiltModel.Node(), built, [], null, [], [])));
        var writer = new CSharpWriter();

        BodyEmitter.EmitMethodBody(constructor, body, writer, new DiagnosticBag(), owner: absorbed ? derived : root);

        Assert.Equal(absorbed, writer.ToString().Contains("var ǀ__default_U = this.__default_U;", StringComparison.Ordinal));
        Assert.Contains(absorbed ? "new Probe.Holder<U>(ǀ__default_U)" : "new Probe.Holder<T>(__default_T)", writer.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void ArrayInTheStaticStorageOfAGenericType_AsksForTheDefaultItsFactoryReads()
    {
        var parameter = Parameter(shapes.Type("Registry"), defaultConstrained: true);
        var array = Array(Close(Maker(), Construct(Holder(), parameter)));
        ((ConcreteType)parameter.DeclaringType!).FieldsList.Add(
            new Field("Shared", shapes.Integer, OwnershipKind.Unrestricted, new MemberModifiers { IsStatic = true }) { Initializer = array });
        _ = Close(parameter, shapes.String);
        _ = Close(parameter, Optional(shapes.String));

        Assert.Contains("(() => new Probe.Holder<T>((MistStaticDefaultFactory<System.Func<T>", EmitInStaticStorage(array).Emitted, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ArrayOfAStructClosedOverARunTimeValue_HoldsAFactoryCarryingTheValue(bool builds)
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

        Assert.Contains("MistHeldFactory.Of((int)(n), static __k => (System.Func<", emitted, StringComparison.Ordinal);
        Assert.Contains(".__CreateDefault(__k)", emitted, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void StructOfAProgramWhoseArraysHoldFactories_ComparesAHeldFactoryAsTheNullOfAnyOtherZero(bool builds)
    {
        var parameter = builds ? Maker() : Keeper();
        var pen = shapes.Type("Pen");
        _ = Slot((ConcreteType)parameter.DeclaringType!, "Z", shapes.Integer);
        _ = Close(parameter, builds ? Construct(Holder(), pen) : shapes.String);
        _ = Close(parameter, builds ? Construct(Holder(), Optional(pen)) : Optional(shapes.String));
        var factory = builds ? "__construct_T_0" : "__default_T";

        var (emitted, runtime) = EmitDeclaration(parameter);

        Assert.Contains($"private readonly MistHeldFactory<System.Func<T>> {factory}ǀ;", emitted, StringComparison.Ordinal);
        Assert.Contains($"private readonly System.Func<T> {factory} => {factory}ǀ.Read;", emitted, StringComparison.Ordinal);
        Assert.Contains($"this.{factory}ǀ = new MistHeldFactory<System.Func<T>>({factory});", emitted, StringComparison.Ordinal);
        Assert.True(emitted.IndexOf("int Z", StringComparison.Ordinal) < emitted.IndexOf("private readonly MistHeldFactory", StringComparison.Ordinal));
        Assert.Contains("private object Compared => MistHeldFactory.Standing(Read);", runtime, StringComparison.Ordinal);
        Assert.Contains("held && object.Equals(Compared, held.Compared);", runtime, StringComparison.Ordinal);
        Assert.Contains("GetHashCode() => Compared?.GetHashCode() ?? 0;", runtime, StringComparison.Ordinal);
    }

    [Fact]
    public void StructClosedOverAValueSlotOfItsWriterAlone_HoldsItsFactoryTheSameWay()
    {
        var parameter = Maker();
        var ring = shapes.Type("Ring", isStruct: true);
        var slot = new TypeParameter("N", 0, ring.Scope, ring) { IsDependent = true, Domain = shapes.Integer };
        ring.TypeParametersList.Add(slot);
        using var routes = SlotRoutes.Enter([slot]);
        _ = Close(parameter, Holding(Construct(ring, slot)));

        var (emitted, _) = EmitDeclaration(parameter);

        Assert.Contains("private readonly MistHeldFactory<System.Func<T>> __construct_T_0ǀ;", emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void StructOfAProgramWhoseRegistryAnswersEveryClosing_KeepsItsFactoryBare()
    {
        var parameter = Maker();
        _ = Close(parameter, Holding(shapes.Type("Pen")));

        var (emitted, _) = EmitDeclaration(parameter);

        Assert.Contains("private readonly System.Func<T> __construct_T_0;", emitted, StringComparison.Ordinal);
        Assert.False(HeldFactories.Used);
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

    [Theory]
    [InlineData(16, 0)]
    [InlineData(40, 24)]
    public void DefaultsOfClosingsThatNest_AreWrittenInlineSixteenDeepAndReadFromTheRegistryBeyond(int depth, int read)
    {
        var parameter = Keeper();
        var holder = Holder();
        IMistType held = Seven("Seven");

        for(var level = 0; level < depth; level++)
        {
            held = Construct(holder, held);
            _ = Close(parameter, held);
        }

        var (_, runtime) = EmitWithRuntime(new DefaultExpression(HandBuiltModel.Node(), parameter));

        var supplied = runtime.Split('\n').Where(line => line.Contains("return (System.Func<", StringComparison.Ordinal)).ToList();
        Assert.Equal(depth, supplied.Count);
        Assert.Equal(read, supplied.Count(line => line.Contains(">>.Supplied));", StringComparison.Ordinal)));
        Assert.InRange(supplied.Max(line => line.Split("() => ").Length - 1), 1, 18);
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

    [Theory]
    [InlineData(false, "(MistStaticFactory<System.Func<T>>.Supplied ?? (() => throw ")]
    [InlineData(true, "__construct_T_0()")]
    public void StaticStorageBuildingAParameterNoConstraintAnswers_ReadsTheRegistryUnlessAHolderCarriesTheFactory(bool inHolder, string expected)
    {
        var parameter = SelfBuilding();
        _ = Close(parameter, shapes.Type("Pen"));
        using var witnesses = ClosingWitnesses.Enter([], factoredParameters: [parameter]);
        using var holder = inHolder ? StaticHolders.Building((ConcreteType)parameter.DeclaringType!) : null;

        var (built, runtime) = EmitInStaticStorage(Creation(parameter));

        Assert.StartsWith(expected, built, StringComparison.Ordinal);
        Assert.Equal(!inHolder, runtime.Contains("return (System.Func<Pen>)(() => new Pen());", StringComparison.Ordinal));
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
    public void StaticDefaultsOfATypeWrittenInsideAnotherGeneric_AreThoseOfTheEnclosingClosings()
    {
        var outer = SelfDefaulting("Outer");
        var outside = (ConcreteType)outer.DeclaringType!;
        var nested = new ClassType("Nested", "Probe", new Scope(null), outside, null) { Modifiers = new MemberModifiers { Accessibility = Accessibility.Public } };
        outside.NestedTypes.Add(nested);
        shapes.Types.Add(nested);
        nested.FieldsList.Add(new Field("Shared", outer, OwnershipKind.Unrestricted, new MemberModifiers { IsStatic = true })
        {
            Initializer = new DefaultExpression(HandBuiltModel.Node(), outer),
        });
        _ = Close(Parameter(nested, "U", defaultConstrained: true), shapes.Integer);
        _ = Close(outer, shapes.String);

        var (_, runtime) = EmitInStaticStorage(new DefaultExpression(HandBuiltModel.Node(), outer));

        Assert.Contains("typeof(System.Func<string>)", runtime, StringComparison.Ordinal);
        Assert.DoesNotContain("typeof(System.Func<T>)", runtime, StringComparison.Ordinal);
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

    [Fact]
    public void AStaticThatABaseBuildsReadsTheDefaultOfTheStructAbsorbingIt()
    {
        var root = shapes.Type("Root", isStruct: true);
        var built = Parameter(root);
        built.ConstraintsList.Add(new ConstructorConstraint([]));
        root.FieldsList.Add(new Field("Shared", built, OwnershipKind.Unrestricted, new MemberModifiers { IsStatic = true }) { Initializer = Creation(built) });
        var derived = shapes.Type("Derived", isStruct: true, Construct(root, Holding(shapes.String)));
        var passing = shapes.Type("Passing", isStruct: true);
        passing.BaseType = Construct(root, Holding(Parameter(passing, "U", defaultConstrained: true)));

        Assert.True(DefaultWitnesses.DefaultsInStaticStorage(passing));
        Assert.False(DefaultWitnesses.DefaultsInStaticStorage(derived));
        Assert.False(DefaultWitnesses.DefaultsInStaticStorage(root));
    }

    [Fact]
    public void ArrayOfAStructBuildingATypeSplitByItsClosings_HoldsAMarkedFactoryCarryingTheWitness()
    {
        var (maker, split, plain) = Splitting();
        var element = Construct(maker, Construct(split, shapes.String));
        using var routes = SlotRoutes.Enter([]);
        using var witnesses = plain();

        var (emitted, _) = EmitWithRuntime(Array(element));

        Assert.StartsWith("MistArray.Stamp(new Probe.Maker<Probe.Split<string>>[2], Probe.Maker<Probe.Split<string>>.__FromParts("
            + "MistHeldFactory.Of<System.Func<Probe.Split<string>>>(() => new Probe.Split<string>(MistClosing<string>.Plain))", emitted, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FactoryThatCapturesOnlyTheWitnessOfASplitType_IsComparedByThePlaceThatWritesIt(bool splits)
    {
        var (maker, split, plain) = Splitting();
        var caller = Parameter(shapes.Type("Caller"), "C");
        var closing = Construct(maker, Construct(split, caller));
        using var routes = SlotRoutes.Enter([]);
        using var witnesses = splits ? plain() : ClosingWitnesses.Enter([]);

        var (emitted, _) = EmitWithRuntime(new NewExpression(HandBuiltModel.Node(), closing, [], null, [], []));

        Assert.Contains(splits
            ? "([MistPlaced] () => new Probe.Split<C>(__closing_C))"
            : "(() => new Probe.Split<C>())", emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void FactoryWrittenInAStructsBody_CopiesTheWitnessItsLambdaCannotReadFromThis()
    {
        var (maker, split, plain) = Splitting();
        var body = shapes.Type("Body", isStruct: true);
        var closing = Construct(maker, Construct(split, Parameter(body, "B")));
        _ = model.TypeInterner.GetOrCreateConstructedType(body, [shapes.String]);
        using var routes = SlotRoutes.Enter([]);
        using var witnesses = plain();
        using var emitting = FieldReceiver.Holding(body, "Body<B>", []);

        var emitted = new Expression[] { Array(closing), new NewExpression(HandBuiltModel.Node(), closing, [], null, [], []) }
            .Select(expression => EmitWithRuntime(expression).Emitted).ToList();

        Assert.All(emitted, text => Assert.Matches(@"__closing_B switch \{ var __closing_Bǀheld => (MistHeldFactory\.|\[MistPlaced\] )", text));
        Assert.All(emitted, text => Assert.Contains("() => new Probe.Split<B>(__closing_Bǀheld)", text, StringComparison.Ordinal));
    }

    [Fact]
    public void ArraysOfAStructBuildingATypeAtTwoLengths_EachHoldTheFactoryOfTheirOwnLength()
    {
        var slots = new HandBuiltSlots();
        var (three, five) = (slots.ArrayOf(slots.Literal(3)), slots.ArrayOf(slots.Literal(5)));
        var (maker, split, plain) = Splitting(three, five);
        using var routes = SlotRoutes.Enter([]);
        using var witnesses = plain();

        var (first, _) = EmitWithRuntime(Array(Construct(maker, Construct(split, three))));
        var (second, _) = EmitWithRuntime(Array(Construct(maker, Construct(split, five))));

        Assert.Contains("(MistHeldFactory.Of<System.Func<Probe.Split<int[]>>>(() => new Probe.Split<int[]>(MistClosing<int[]>.Plain.At([(int)(3)])))", first, StringComparison.Ordinal);
        Assert.Contains("(MistHeldFactory.Of<System.Func<Probe.Split<int[]>>>(() => new Probe.Split<int[]>(MistClosing<int[]>.Plain.At([(int)(5)])))", second, StringComparison.Ordinal);
    }

    [Fact]
    public void ZeroOfAStructDefaultingATypeAtTwoLengths_DefaultsTheFirstLengthTheProgramWrites()
    {
        var slots = new HandBuiltSlots();
        var defaulting = Parameter(shapes.Type("Defaulting", isStruct: true), defaultConstrained: true);
        var split = shapes.Type("Split", isStruct: true);
        var s = Parameter(split, "S");
        _ = Close(defaulting, Construct(split, slots.ArrayOf(slots.Literal(5))));
        _ = Close(defaulting, Construct(split, slots.ArrayOf(slots.Literal(3))));
        using var routes = SlotRoutes.Enter([]);
        using var witnesses = ClosingWitnesses.Enter([s], sizedParameters: [s], plainParameters: [s]);

        var (_, runtime) = EmitWithRuntime(new DefaultExpression(HandBuiltModel.Node(), defaulting));

        Assert.Contains("(() => Probe.Split<int[]>.__CreateDefault(MistClosing<int[]>.Plain.At([(int)(5)])));", runtime, StringComparison.Ordinal);
    }

    [Fact]
    public void StaticStorageOfAStructBuildingTheTypesOwnParameter_StartsFromTheZero()
    {
        var (maker, _, plain) = Splitting();
        var cell = shapes.Type("Cell");
        var c = Parameter(cell, "C");
        c.ConstraintsList.Add(new ConstructorConstraint([]));
        using var routes = SlotRoutes.Enter([]);
        using var witnesses = plain();
        _ = model.TypeInterner.GetOrCreateConstructedType(cell, [Construct(shapes.Types.OfType<ConcreteType>().Single(type => type.Name == "Split"), shapes.String)]);
        using var zeroed = Entered();
        using var emitting = FieldReceiver.Holding(cell, "Cell<C>", []);
        using var native = ConstructorWitnesses.NativeScope();

        Assert.DoesNotContain("MistHeldFactory", StructStamp.ForStaticStorage(Construct(maker, c), new DiagnosticBag()) ?? "", StringComparison.Ordinal);
    }

    private (ConcreteType Maker, ConcreteType Split, Func<IDisposable> Plain) Splitting(params IMistType[] closings)
    {
        var built = Maker();
        var split = shapes.Type("Split");
        _ = Parameter(split, "S");
        foreach(var closing in closings.Length == 0 ? [shapes.String, Optional(shapes.String)] : closings)
        {
            _ = Close(built, Construct(split, closing));
        }

        return ((ConcreteType)built.DeclaringType!, split, plain);

        IDisposable plain()
        {
            var witnessed = shapes.Types.OfType<ConcreteType>().SelectMany(type => type.TypeParametersList).Where(parameter => parameter != built).ToList();
            return ClosingWitnesses.Enter(witnessed, [built], witnessed, witnessed, [built], placedParameters: closings.Length == 0 ? witnessed : []);
        }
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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ATupleNewtypeHoldsNoWitnessForAZeroedValueToLack(bool isNewtype)
    {
        var outer = shapes.Type("Outer<>");
        _ = Parameter(outer, defaultConstrained: true);
        var nested = isNewtype
            ? new TupleNewtype("Row", "Probe", null, outer) { Shape = new TupleType([shapes.Integer]) }
            : new StructType("Row", "Probe", null, outer, null);
        shapes.Types.Add(nested);

        using var entered = Entered();

        Assert.Equal(!isNewtype, ZeroedFactories.DefaultsPossible);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DefaultsOfAStructNamedInsideItsGenericOwner_AreRegisteredAsTheProgramClosesTheOwner(bool namesTheOwner)
    {
        var outer = shapes.Type("Outer<>");
        var around = Parameter(outer, "Z", defaultConstrained: true);
        var nested = new StructType("Cell<>", "Probe", new Scope(null), outer, null);
        var own = Parameter(nested, "T", defaultConstrained: true);
        shapes.Types.Add(nested);
        var closed = Close(around, shapes.String);
        _ = model.TypeInterner.GetOrCreateConstructedType(nested, [shapes.Integer], namesTheOwner ? closed : null);
        _ = model.TypeInterner.GetOrCreateConstructedType(nested, [], closed);

        var (_, runtime) = EmitWithRuntime(new DefaultExpression(HandBuiltModel.Node(), own));

        Assert.Equal(["int", "string"], runtime.Split('\n').Where(line => line.Contains("if(type == typeof(System.Func<", StringComparison.Ordinal))
            .Select(line => line.Split("Func<")[1].Split('>')[0]).Order(StringComparer.Ordinal));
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

    private (string Emitted, string Runtime) EmitDeclaration(TypeParameter parameter)
    {
        var writer = new CSharpWriter();
        var runtime = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        var anyEmitted = false;
        HeldFactories.Reset();

        using(Entered())
        {
            TypeEmitter.Emit((ConcreteType)parameter.DeclaringType!, ConstraintClosureMap.Build(model, diagnostics), model.VariadicUses, writer, diagnostics, ref anyEmitted);
            HeldFactories.Emit(runtime);
        }

        return (writer.ToString(), runtime.ToString());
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