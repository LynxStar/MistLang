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

/// <summary>
/// Closings on a reference and on the same reference or its absence, which C# makes one type, each keep their own static
/// storage (generics-type-arguments Requirement 10 with runtime-dependent-values Requirement 10.1).
/// </summary>
[Trait("Tier", "2")]
public sealed class AbsentClosingTests
{
    private readonly GenericDefaultShapes shapes = new();

    private readonly ProgramModelClass model = new();

    private readonly ConcreteType registry;

    private readonly TypeParameter t;

    private readonly Field shared;

    public AbsentClosingTests()
    {
        registry = shapes.Type("Registry");
        t = Parameter(registry);
        shared = new Field("Shared", shapes.Integer, OwnershipKind.Unrestricted, new MemberModifiers { Accessibility = Accessibility.Public, IsStatic = true }) { DeclaringType = registry };
        registry.FieldsList.Add(shared);
    }

    [Fact]
    public void ATypeIsSplitWhereTheProgramReadsTheStaticsOfBothClosings()
    {
        Assert.Equal([t], Split(Close(shapes.String), Close(Optional(shapes.String))));
    }

    [Fact]
    public void ATypeIsLeftWholeWhereTheProgramReadsTheStaticsOfOneOrWhereCSharpTellsTheTwoApart()
    {
        _ = Close(Optional(shapes.String));
        var count = shapes.Type("Count", isStruct: true);

        Assert.Empty(Split(Close(shapes.String)));
        Assert.Empty(Split(Close(count), Close(Optional(count))));
    }

    [Fact]
    public void AParameterThatPassesAnAbsenceOnTakesAWitnessAndOneThatPassesNoneDoesNot()
    {
        var o = Parameter(shapes.Type("Outer"));
        var i = Parameter(shapes.Type("Idle"));
        List<(IHasTypeParameters Definition, IReadOnlyList<IMistType> Arguments)> fills =
            [(registry, [o]), ((ConcreteType)o.DeclaringType!, [Optional(shapes.String)]), (registry, [i]), ((ConcreteType)i.DeclaringType!, [shapes.String])];
        var sensitivity = SlotSensitivity.Discover([], [registry], fills, null);

        Assert.True(ClosingWitnesses.Sized(sensitivity, fills, [], [], [], _ => [t]).SetEquals([t, o]));
        Assert.Empty(ClosingWitnesses.Sized(sensitivity, fills, [], [], []));
    }

    [Fact]
    public void AnAbsenceThatCannotBeHeldLeavesTheTypeSplitForItsLengths()
    {
        var slots = new HandBuiltSlots();
        var holder = shapes.Type("Holder", isStruct: true);
        var h = Parameter(holder, "S");
        var stamped = shapes.Type("Stamped");
        Parameter(stamped, "B").ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Stampable));
        _ = Close(h);
        _ = model.TypeInterner.GetOrCreateConstructedType(stamped, [model.TypeInterner.GetOrCreateConstructedType(holder, [Optional(shapes.String)])]);
        Declare(Close(slots.ArrayOf(slots.Literal(3))), Close(slots.ArrayOf(slots.Literal(5))), Close(shapes.String), Close(Optional(shapes.String)));
        using var routes = SlotRoutes.Enter([]);
        using var witnesses = ClosingWitnesses.Enter(model, new DiagnosticBag());

        Assert.True(ClosingWitnesses.IsWitnessed(t));
        Assert.False(ClosingWitnesses.HoldsAbsences);
        Assert.DoesNotContain("MistAbsence", Emit(Read(Optional(shapes.String))), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ATypeAStructBuildsThroughAStoredFactoryIsLeftWholeOnlyWhereCSharpZeroesTheStruct(bool zeroed)
    {
        var maker = shapes.Type("Maker", isStruct: true);
        var m = Parameter(maker, "M");
        m.ConstraintsList.Add(new ConstructorConstraint([]));
        List<(IHasTypeParameters Definition, IReadOnlyList<IMistType> Arguments)> fills =
            [(registry, [shapes.String]), (registry, [Optional(shapes.String)]), (maker, [Construct(registry, shapes.String)])];
        var sensitivity = SlotSensitivity.Discover([], [registry], fills, null);

        Assert.Equal(zeroed ? [] : [t], ClosingWitnesses.Sized(sensitivity, fills, [], zeroed ? [Construct(maker, Construct(registry, shapes.String))] : [], [], _ => [t]));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ATypeAStructBuildsIsLeftWholeWhereStaticStorageOfATypeParameterStartsFromTheStructsZero(bool startsFromZero)
    {
        var maker = shapes.Type("Maker", isStruct: true);
        Parameter(maker, "M").ConstraintsList.Add(new ConstructorConstraint([]));
        var cell = shapes.Type("Cell");
        var c = Parameter(cell, "C");
        cell.FieldsList.Add(new Field("held", startsFromZero ? c : Optional(c), OwnershipKind.Unrestricted, new MemberModifiers { IsStatic = true }) { DeclaringType = cell });
        _ = model.TypeInterner.GetOrCreateConstructedType(cell, [model.TypeInterner.GetOrCreateConstructedType(maker, [Close(shapes.String)])]);
        Declare(Close(shapes.String), Close(Optional(shapes.String)));
        using var routes = SlotRoutes.Enter([]);
        using var witnesses = ClosingWitnesses.Enter(model, new DiagnosticBag());

        Assert.Equal(!startsFromZero, ClosingWitnesses.HoldsAbsences);
    }

    [Fact]
    public void AStaticStructIsLeftToItsZeroOnlyWhereItBuildsTheTypeParameterItself()
    {
        var maker = shapes.Type("Maker", isStruct: true);
        Parameter(maker, "M").ConstraintsList.Add(new ConstructorConstraint([]));
        var cell = shapes.Type("Cell");
        var c = Parameter(cell, "C");
        List<(IHasTypeParameters Definition, IReadOnlyList<IMistType> Arguments)> fills =
            [(registry, [shapes.String]), (registry, [Optional(shapes.String)]), (registry, [c]), (maker, [Construct(registry, c)]), (cell, [shapes.String])];
        var sensitivity = SlotSensitivity.Discover([], [registry], fills, null);

        Assert.Contains(t, ClosingWitnesses.Sized(sensitivity, fills, [], [], [], _ => [t], [Construct(maker, Construct(registry, c))]));
        fills.AddRange([(maker, [c]), (cell, [Construct(registry, shapes.String)])]);
        Assert.Empty(ClosingWitnesses.Sized(sensitivity, fills, [], [], [], _ => [t], [Construct(maker, c)]));
    }

    [Fact]
    public void ATypeSplitOnlyByLengthsIsHandedNoAbsence()
    {
        var u = Parameter(shapes.Type("Outer"), "U");
        using var routes = SlotRoutes.Enter([]);
        using var witnesses = ClosingWitnesses.Enter([t, u], sizedParameters: [t], plainParameters: [t, u], placedParameters: [u]);

        Assert.Equal("Probe.Registry<string>.__StaticsOf(MistClosing<string>.Plain).Shared", Emit(Read(Optional(shapes.String))).Replace("?", "", StringComparison.Ordinal));
        Assert.Equal("Probe.Registry<U>.__StaticsOf(__closing_U.Unplaced()).Shared", Emit(Read(u)));
    }

    [Fact]
    public void StaticStorageOfASplitStructStartsFromTheZeroAndNotFromItsDeclaredDefault()
    {
        var own = shapes.Type("Own", isStruct: true);
        var o = Parameter(own, "O");
        _ = Slot(own, "Count", shapes.Integer, HandBuiltModel.Literal(shapes.Integer, 5));
        var closing = Construct(own, shapes.String);
        using var routes = SlotRoutes.Enter([]);
        using var witnesses = ClosingWitnesses.Enter([o], plainParameters: [o], placedParameters: [o]);

        Assert.Contains("__FromParts(MistClosing<string>.Plain, default(int), ", StructStamp.ForStaticStorage(closing, new DiagnosticBag()), StringComparison.Ordinal);
        Assert.Contains("__CreateDefault(", StructStamp.Of(closing, new DiagnosticBag()), StringComparison.Ordinal);
    }

    [Fact]
    public void AStaticIsFoundByThePlaceOfEachOptionalCSharpDrops()
    {
        using var routes = SlotRoutes.Enter([]);
        using var witnesses = Entered(t);

        Assert.Equal("Probe.Registry<string>.__StaticsOf(MistClosing<string>.Plain).Shared", Emit(Read(shapes.String)));
        Assert.EndsWith(".At([new MistAbsence(\"\")])).Shared", Emit(Read(Optional(shapes.String))), StringComparison.Ordinal);
        Assert.EndsWith(".At([new MistAbsence(\"1.\")])).Shared", Emit(Read(new TupleType([shapes.String, Optional(shapes.String)]))), StringComparison.Ordinal);
        Assert.DoesNotContain("MistAbsence", Emit(Read(Optional(shapes.Type("Count", isStruct: true)))), StringComparison.Ordinal);
    }

    [Fact]
    public void ABodyPassesItsAbsencesOnFromThePlaceItsParameterFills()
    {
        var u = Parameter(shapes.Type("Outer"), "U");
        using var routes = SlotRoutes.Enter([]);
        using var witnesses = Entered(t, u);

        Assert.Equal("Probe.Registry<U>.__StaticsOf(__closing_U).Shared", Emit(Read(u)));
        Assert.EndsWith(".At([..(MistAbsence.Within(\"1.\", __closing_U.Lengths))])).Shared", Emit(Read(new TupleType([shapes.Integer, u]))), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AConversionIntoASplitTypeIsAMethodThatTakesTheWitness(bool split)
    {
        var conversion = HandBuiltModel.Conversion(registry, shapes.Integer, Construct(registry, t));
        using var routes = SlotRoutes.Enter([]);
        using var witnesses = split ? Entered(t) : ClosingWitnesses.Enter([]);
        var writer = new CSharpWriter();

        CastOperatorEmitter.Emit(conversion, writer, new DiagnosticBag());

        Assert.Contains(split ? "(MistClosing<T> __closing_T, int " : " operator Probe.Registry<T>(int ", writer.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void AStaticDefaultOfASplitTypeIsSuppliedByTheWitnessOfItsClosing()
    {
        t.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Default));
        shared.Initializer = new DefaultExpression(HandBuiltModel.Node(), t);
        Declare(Close(shapes.String), Close(Optional(shapes.String)));
        using var routes = SlotRoutes.Enter([]);
        using var witnesses = Entered(t);
        using var emitting = FieldReceiver.Holding(registry, "Registry<T>", []);
        using var native = ConstructorWitnesses.NativeScope();
        using var zeroed = ZeroedFactories.Enter(model);
        var runtime = new CSharpWriter();

        var emitted = Emit(shared.Initializer);
        ZeroedFactories.Emit(runtime);

        Assert.StartsWith("(MistStaticDefaultFactory<System.Func<T>, Registry<T>>.Of(__closing_T) ?? ", emitted, StringComparison.Ordinal);
        Assert.Contains("SequenceEqual(closing, new object[] { MistClosing<string>.Plain }))", runtime.ToString(), StringComparison.Ordinal);
        Assert.Contains(".At([new MistAbsence(\"\")]) }))", runtime.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheRuntimeHoldsAbsencesOnlyWhereATypeIsSplitByOne(bool split)
    {
        using var witnesses = ClosingWitnesses.Enter([t], sizedParameters: [t], placedParameters: split ? [t] : []);
        var writer = new CSharpWriter();

        ClosingWitnesses.Emit(writer);

        Assert.Equal(split, writer.ToString().Contains("record struct MistAbsence", StringComparison.Ordinal));
    }

    private HashSet<TypeParameter> Split(params ConstructedType[] read)
    {
        Declare(read);
        return AbsentClosings.Split(model, new LengthClosings(model.TypeInterner.ConstructedTypes.Select(type => ((IHasTypeParameters)type.Definition, type.TypeArguments)), []));
    }

    private void Declare(params ConstructedType[] read)
    {
        var program = shapes.Type("Program");
        program.MethodsList.Add(new Method("Main", shapes.Integer, [], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = program,
            Body = HandBuiltModel.Block([.. read.Select(type => new ExpressionStatement(new TypeReferenceExpression(HandBuiltModel.Node(), type)))]),
        });
        shapes.Types.ForEach(type => model.RegisterType(type));
        var unit = new CompilationUnit { SourcePath = "hand-built.mist" };
        unit.Types.AddRange(shapes.Types.OfType<DeclaredType>());
        model.AddSelfAssembly("Probe").CompilationUnits.Add(unit);
    }

    private static IDisposable Entered(params TypeParameter[] parameters)
    {
        return ClosingWitnesses.Enter(parameters, sizedParameters: parameters, plainParameters: parameters, placedParameters: parameters);
    }

    private ConstructedType Close(IMistType argument)
    {
        return model.TypeInterner.GetOrCreateConstructedType(registry, [argument]);
    }

    private static UnionType Optional(IMistType type)
    {
        return new UnionType([type, new StructType("Void", "Standard", new Scope(null), null, null)]);
    }

    private MemberAccessExpression Read(IMistType argument)
    {
        var closing = Construct(registry, argument);
        return new MemberAccessExpression(
            HandBuiltModel.Node(), new TypeReferenceExpression(HandBuiltModel.Node(), closing), "Shared", shapes.Integer, member: new FieldResult(shared, closing, []));
    }

    private static string Emit(Expression expression)
    {
        var writer = new CSharpWriter();
        BodyEmitter.EmitExpression(expression, writer, new DiagnosticBag());
        return writer.ToString();
    }
}