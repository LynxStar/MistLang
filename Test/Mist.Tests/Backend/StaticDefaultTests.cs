using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.GenericDefaultShapes;

namespace Mist.Tests.Backend;

public sealed class StaticDefaultTests
{
    private static readonly MemberModifiers Static = new() { IsStatic = true };

    private readonly GenericDefaultShapes shapes = new();

    [Theory]
    [InlineData("string", true)]
    [InlineData("class", true)]
    [InlineData("struct-with-an-initializer", true)]
    [InlineData("enum-with-a-default", true)]
    [InlineData("constrained-parameter", true)]
    [InlineData("struct-over-a-constrained-parameter", true)]
    [InlineData("tuple-holding-a-default", true)]
    [InlineData("integer", false)]
    [InlineData("pack-newtype-holding-a-default", true)]
    [InlineData("pack-newtype-of-zeroes", false)]
    [InlineData("tuple-of-zeroes", false)]
    [InlineData("tuple-holding-a-constructor", false)]
    [InlineData("struct-of-zeroes", false)]
    [InlineData("struct-of-an-optional", false)]
    [InlineData("optional", false)]
    [InlineData("enum-without-a-default", false)]
    [InlineData("class-with-a-constructor", false)]
    [InlineData("abstract", false)]
    [InlineData("function", false)]
    [InlineData("free-parameter", false)]
    [InlineData("struct-over-a-free-parameter", false)]
    [Trait("Tier", "1")]
    public void Needs_IsTrueOnlyWhereTheTypeHasADefaultTheZeroIsNot(string shape, bool needed)
    {
        Assert.Equal(needed, StaticDefaults.Needs(Shaped(shape)));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void PlanningAndEmission_LeaveSourceInitializersUntouched()
    {
        var owner = HandBuiltModel.Class("Owner");
        var field = Declared(owner, "Field", shapes.Inner(), 10);
        var written = Declared(owner, "Written", shapes.Inner(), 20, HandBuiltModel.Literal(shapes.Integer, 1L));
        var instance = Slot(owner, "Instance", shapes.Inner());
        var auto = new Property("Auto", shapes.String, Static) { DeclarationNode = HandBuiltModel.Node(30), Getter = new PropertyAccessor { IsAuto = true } };
        var computed = new Property("Computed", shapes.String, Static) { DeclarationNode = HandBuiltModel.Node(40), Getter = new PropertyAccessor() };
        owner.PropertiesList.AddRange([auto, computed]);

        using var entered = StaticDefaults.Enter([owner]);
        var planned = StaticDefaults.Bodies(new ProgramModel.Model.ProgramModel()).ToList();
        Assert.Same(field.Type, Assert.IsType<DefaultExpression>(StaticDefaults.Initializer(field)).Type);
        Assert.Same(StaticDefaults.Initializer(field), planned.Single(body => body.Member == field).Root);
        Assert.Same(StaticDefaults.Initializer(auto), planned.Single(body => body.Member == auto).Root);
        Assert.Same(written.Initializer, StaticDefaults.Initializer(written));
        Assert.Null(StaticDefaults.Initializer(instance));
        Assert.Null(StaticDefaults.Initializer(computed));
        Assert.Equal([field, auto, written, instance], ClassStorageEmitter.InEmissionOrder(owner));
        Assert.Null(field.Initializer);
        Assert.Null(auto.Initializer);
        Assert.NotNull(written.Initializer);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ATupleStartsWithTheDefaultOfEachElement()
    {
        var owner = HandBuiltModel.Class("Owner");
        var field = Declared(owner, "Pair", new TupleType([shapes.Inner(), new TupleType([shapes.String, shapes.Integer])]), 10);

        using var entered = StaticDefaults.Enter([owner]);

        var pair = Assert.IsType<TupleLiteralExpression>(StaticDefaults.Initializer(field));
        _ = Assert.IsType<DefaultExpression>(pair.Elements[0]);
        Assert.All(Assert.IsType<TupleLiteralExpression>(pair.Elements[1]).Elements, element => Assert.IsType<DefaultExpression>(element));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AnImpliedDefault_StandsAheadOfEveryWrittenInitializer()
    {
        var owner = HandBuiltModel.Class("Owner");
        var first = Declared(owner, "First", shapes.Integer, 10, HandBuiltModel.Literal(shapes.Integer, 1L));
        var implied = Declared(owner, "Implied", shapes.Inner(), 20);
        var second = Declared(owner, "Second", shapes.Integer, 30, HandBuiltModel.Literal(shapes.Integer, 2L));

        using var entered = StaticDefaults.Enter([owner]);

        Assert.Equal([implied, first, second], ClassStorageEmitter.InEmissionOrder(owner));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Trait("Tier", "2")]
    public void AnImpliedDefaultThatReadsAStaticOfItsOwner_FollowsIt(bool throughAConstructedField)
    {
        var owner = HandBuiltModel.Class("Owner");
        var first = Declared(owner, "First", shapes.Integer, 10, HandBuiltModel.Literal(shapes.Integer, 1L));
        var limit = Declared(owner, "Limit", shapes.Integer, 20, HandBuiltModel.Literal(shapes.Integer, 6L));
        var last = Declared(owner, "Last", shapes.Integer, 30, HandBuiltModel.Literal(shapes.Integer, 2L));
        IMistType reading = shapes.Type("Reading");
        _ = Slot((ConcreteType)reading, "N", shapes.Integer, new FieldReferenceExpression(HandBuiltModel.Node(), limit));
        if(throughAConstructedField)
        {
            var holder = shapes.Type("Holder");
            _ = Slot(holder, "Held", reading, new NewExpression(HandBuiltModel.Node(), reading, [], null, [], null));
            reading = holder;
        }

        var implied = Declared(owner, "Implied", reading, 5);
        var plain = Declared(owner, "Plain", shapes.Inner(), 40);

        using var entered = StaticDefaults.Enter([owner]);

        Assert.Equal([plain, first, limit, implied, last], ClassStorageEmitter.InEmissionOrder(owner));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Trait("Tier", "2")]
    public void OnlyConstructedArgumentsDelayAStaticDefault(bool used)
    {
        var owner = HandBuiltModel.Class("Owner");
        var early = Declared(owner, "Early", shapes.Integer, 10, HandBuiltModel.Literal(shapes.Integer, 1L));
        var limit = Declared(owner, "Limit", shapes.Integer, 20, HandBuiltModel.Literal(shapes.Integer, 6L));
        var reading = shapes.Type("Reading");
        _ = Slot(reading, "N", shapes.Integer, new FieldReferenceExpression(HandBuiltModel.Node(), limit));
        var holder = shapes.Type("Holder");
        var parameter = Parameter(holder);
        if(used)
        {
            _ = Slot(holder, "Held", parameter);
        }

        var closed = Construct(holder, reading);
        var field = Declared(owner, "Field", closed, 30);
        var property = new Property("Auto", closed, Static) { DeclarationNode = HandBuiltModel.Node(40), Getter = new PropertyAccessor { IsAuto = true } };
        owner.PropertiesList.Add(property);

        using var entered = StaticDefaults.Enter([owner]);

        Assert.Equal(used ? [early, limit, field, property] : [field, property, early, limit], ClassStorageEmitter.InEmissionOrder(owner));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ADefaultOverrideRemovesTheReplacedInitializersDependency()
    {
        var owner = HandBuiltModel.Class("Owner");
        var limit = Declared(owner, "Limit", shapes.Integer, 10, HandBuiltModel.Literal(shapes.Integer, 6L));
        var reading = shapes.Type("Reading");
        _ = Slot(reading, "N", shapes.Integer, new FieldReferenceExpression(HandBuiltModel.Node(), limit));
        Block(reading, new DefaultValueEntry("N", HandBuiltModel.Literal(shapes.Integer, 9L)));
        var field = Declared(owner, "Field", reading, 20);

        using var entered = StaticDefaults.Enter([owner]);

        Assert.Equal([field, limit], ClassStorageEmitter.InEmissionOrder(owner));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Trait("Tier", "1")]
    public void ARefinementWithoutAnAdmittedZeroPreventsDefaultingTheWholeTupleNewtype(bool nested)
    {
        var pair = new TupleNewtype("Pair", "Probe", new Scope(null), null);
        var parameter = Parameter(pair);
        pair.Shape = new TupleType([shapes.String, parameter]);
        _ = Slot(pair, "Item1", shapes.String);
        _ = Slot(pair, "Item2", parameter);
        var refused = HandBuiltModel.Refined(shapes.Inner(), "Restricted");

        Assert.False(StaticDefaults.Needs(Construct(pair, nested ? new TupleType([shapes.Integer, refused]) : refused)));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ASingleElementTupleSeedCallsTheTupleConstructor()
    {
        var owner = HandBuiltModel.Class("Owner");
        var field = Declared(owner, "Single", new TupleType([shapes.Inner()]), 10);
        using var entered = StaticDefaults.Enter([owner]);
        var writer = new CSharpWriter();

        BodyEmitter.EmitExpression(StaticDefaults.Initializer(field)!, writer, new DiagnosticBag());

        Assert.Contains("ValueTuple<Inner>(Inner.__CreateDefault())", writer.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ASpreadNestedInAnotherTupleUsesItsElementsInsteadOfAnAbsentFactory()
    {
        var row = new TupleNewtype("Row", "Probe", new Scope(null), null);
        var pack = Parameter(row, "Ts");
        pack.PackKind = TypePackKind.Unbracketed;
        row.Shape = new TupleType([new SpreadType(pack)]);
        row.CloneSourceType = row.Shape;
        var argument = new LiftedType(HandBuiltModel.Class("Type"), new TypePackValue([shapes.Inner()]));
        var nested = Construct(row, argument);
        var tuple = new TupleType([nested, shapes.Integer]);

        Assert.True(StaticDefaults.Needs(tuple));
        Assert.Contains("ValueTuple<Inner>(Inner.__CreateDefault())", DefaultSynthesis.StorageZero(tuple), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Trait("Tier", "2")]
    public void AStaticThatSpreadsItsOwnersPackStartsFromTheDefaultOfEachElement(bool isNewtype)
    {
        var owner = shapes.Type("Owner");
        var pack = Parameter(owner, "Ts", defaultConstrained: true);
        pack.PackKind = TypePackKind.Unbracketed;
        var row = new TupleNewtype("Row", "Probe", new Scope(null), null);
        var spread = Parameter(row, "Rs");
        spread.PackKind = TypePackKind.Unbracketed;
        row.Shape = new TupleType([new SpreadType(spread)]);
        row.CloneSourceType = row.Shape;
        var field = Declared(owner, "Field", isNewtype
            ? Construct(row, new LiftedType(HandBuiltModel.Class("Type"), new TypePackValue([new SpreadType(pack)]))) : new TupleType([new SpreadType(pack)]), 10);
        using var entered = StaticDefaults.Enter([owner]);
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        Assert.True(DefaultWitnesses.DefaultsInStaticStorage(owner));
        using var specialization = Monomorph.For(owner.TypeParametersList, [2])!.Enter();
        BodyEmitter.EmitExpression(StaticDefaults.Initializer(field)!, writer, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Matches(@"\(.*__default_T1.*, .*__default_T2.*\)", writer.ToString());
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ANewtypeOverATuple_DeclaresTheFactoryItsDefaultCalls()
    {
        var pair = new TupleNewtype("Pair", "Probe", new Scope(null), null) { Shape = new TupleType([shapes.Inner(), shapes.String]) };
        var refused = new TupleNewtype("Refused", "Probe", new Scope(null), null) { Shape = new TupleType([shapes.Connection()]) };
        _ = Slot(refused, "Item1", shapes.Connection());

        _ = Slot(pair, "tupleλItem1", shapes.Inner());
        _ = Slot(pair, "tupleλItem2", shapes.String);

        Assert.Contains("public static Pair __CreateDefault()", Emitted(pair), StringComparison.Ordinal);
        Assert.Contains("this.tupleλItem1 = Inner.__CreateDefault();", Emitted(pair), StringComparison.Ordinal);
        Assert.DoesNotContain("__CreateDefault", Emitted(refused), StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void NestedTupleNewtype_InitializesBothKindsOfStaticStorageThroughItsFactory()
    {
        var nested = new TupleType([shapes.String, shapes.Inner()]);
        var pair = new TupleNewtype("Pair", "Probe", new Scope(null), null) { Shape = new TupleType([shapes.String, nested]) };
        _ = Slot(pair, "tupleλItem1", shapes.String);
        _ = Slot(pair, "tupleλItem2", nested);
        var owner = HandBuiltModel.Class("Owner");
        var field = Declared(owner, "Field", pair, 10);
        var property = new Property("Auto", pair, Static) { DeclarationNode = HandBuiltModel.Node(20), Getter = new PropertyAccessor { IsAuto = true } };
        owner.PropertiesList.Add(property);

        using var entered = StaticDefaults.Enter([owner]);

        Assert.Same(pair, Assert.IsType<DefaultExpression>(StaticDefaults.Initializer(field)).Type);
        Assert.Same(pair, Assert.IsType<DefaultExpression>(StaticDefaults.Initializer(property)).Type);
        Assert.Contains("this.tupleλItem2 = (\"\", Inner.__CreateDefault());", Emitted(pair), StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void TupleNewtype_WitnessBuildsEachElementOfTheSubstitutedTuple()
    {
        var pair = new TupleNewtype("Pair", "Probe", new Scope(null), null);
        var parameter = Parameter(pair);
        pair.Shape = new TupleType([shapes.Integer, parameter]);
        _ = Slot(pair, "Item1", shapes.Integer);
        _ = Slot(pair, "Item2", parameter);
        var closed = Construct(pair, new TupleType([shapes.String, new TupleType([shapes.String, shapes.Inner()])]));

        Assert.True(StaticDefaults.Needs(closed));
        Assert.Equal(["() => (\"\", (\"\", Inner.__CreateDefault()))"], DefaultWitnesses.FactoryArguments(pair, closed));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void StaticTupleWitness_RegistersTheEnclosingParametersDefault()
    {
        var owner = shapes.Type("Holder", isStruct: true);
        var parameter = Parameter(owner, defaultConstrained: true);
        var pair = new TupleNewtype("Pair", "Probe", new Scope(null), null);
        _ = Slot(pair, "Item1", Parameter(pair));
        var closed = Construct(pair, new TupleType([shapes.Integer, parameter]));
        _ = Declared(owner, "Field", closed, 10);

        using var entered = StaticDefaults.Enter([owner]);

        Assert.True(DefaultWitnesses.DefaultsInStaticStorage(owner));
        Assert.Equal(new ConstructorInput(parameter, Nested: true), Assert.Single(ConstructorWitnesses.DefaultInputs(closed)));
    }

    private static string Emitted(TupleNewtype clone)
    {
        var writer = new CSharpWriter();
        TupleNewtypeEmitter.Emit(clone, writer, new DiagnosticBag());
        return writer.ToString();
    }

    private static Field Declared(ConcreteType owner, string name, IMistType type, int offset, Expression? initializer = null)
    {
        var field = new Field(name, type, OwnershipKind.Unrestricted, Static)
        {
            DeclaringType = owner,
            DeclarationNode = HandBuiltModel.Node(offset),
            Initializer = initializer,
        };
        owner.FieldsList.Add(field);
        return field;
    }

    private IMistType Shaped(string shape)
    {
        var integer = new StructType("Int32", "Standard", new Scope(null), null, null) { Modifiers = new MemberModifiers { IsIntrinsic = true } };
        var optional = new UnionType([integer, new StructType("Void", "Standard", new Scope(null), null, null)]);
        var value = shapes.Type("Value", isStruct: true);

        switch(shape)
        {
            case "string":
                return shapes.String;
            case "class":
                return shapes.Inner();
            case "struct-with-an-initializer":
                _ = Slot(value, "N", integer, HandBuiltModel.Literal(integer, 5L));
                return value;
            case "enum-with-a-default" or "enum-without-a-default":
                var mode = HandBuiltModel.Enum("Mode", integer);
                mode.MembersList.Add(new EnumMember("Active", isDefault: shape == "enum-with-a-default", value: null));
                return mode;
            case "constrained-parameter" or "free-parameter":
                return Parameter(value, defaultConstrained: shape == "constrained-parameter");
            case "struct-over-a-constrained-parameter" or "struct-over-a-free-parameter":
                return Construct(shapes.Box(isStruct: true), Parameter(value, defaultConstrained: shape == "struct-over-a-constrained-parameter"));
            case "tuple-holding-a-default":
                return new TupleType([integer, shapes.String]);
            case "pack-newtype-holding-a-default" or "pack-newtype-of-zeroes":
                var spread = new TupleNewtype("Spread", "Probe", new Scope(null), null);
                var pack = new TypeParameter("Ts", 0, spread.Scope, spread) { PackKind = TypePackKind.Unbracketed };
                spread.TypeParametersList.Add(pack);
                spread.Shape = new TupleType([new SpreadType(pack), integer]);
                _ = HandBuiltModel.Conversion(spread, spread.Shape, spread, isImplicit: false);
                return Construct(spread, new LiftedType(HandBuiltModel.Class("Type"), new TypePackValue([shape == "pack-newtype-of-zeroes" ? integer : shapes.String])));
            case "tuple-of-zeroes":
                return new TupleType([integer, integer]);
            case "tuple-holding-a-constructor":
                return new TupleType([shapes.String, shapes.Connection()]);
            case "integer":
                return integer;
            case "struct-of-zeroes":
                _ = Slot(value, "N", integer);
                return value;
            case "struct-of-an-optional":
                _ = Slot(value, "N", optional);
                return value;
            case "optional":
                return optional;
            case "class-with-a-constructor":
                return shapes.Connection();
            case "abstract":
                return new AbstractType("Thing", "Probe", new Scope(null), null, null);
            default:
                return new FunctionType([], integer);
        }
    }
}