using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.GenericDefaultShapes;

namespace Mist.Tests.Construction;

[Trait("Tier", "1")]
public sealed class ConstructedDefaultabilityTests
{
    private readonly GenericDefaultShapes shapes = new();

    [Fact]
    public void ZeroNeededRevisitsADeclarationCutShortByACycle()
    {
        var first = shapes.Box(name: "First");
        var second = shapes.Type("Second");
        _ = Slot(first, "Next", Construct(second, first.TypeParametersList[0]));
        _ = Slot(second, "Next", Construct(first, Parameter(second)));
        var owner = shapes.Type("Owner");
        var parameter = Parameter(owner);
        _ = Slot(owner, "A", Construct(first, shapes.Integer));
        _ = Slot(owner, "B", Construct(second, parameter));

        Assert.Equal([parameter], Defaultability.ZeroNeeded(owner));
    }

    [Fact]
    public void ASpreadInsideATupleNewtypeRequiresTheDefaultsOfItsClosedElements()
    {
        var row = new TupleNewtype("Row", "Probe", new Scope(null), null);
        var pack = Parameter(row, "Ts");
        pack.PackKind = TypePackKind.Unbracketed;
        row.Shape = new TupleType([new SpreadType(pack)]);
        var wrapper = new TupleNewtype("Wrap", "Probe", new Scope(null), null);
        var element = Parameter(wrapper);
        var arguments = new LiftedType(HandBuiltModel.Class("Type"), new TypePackValue([element]));
        _ = Slot(wrapper, "Item1", Construct(row, arguments));

        Assert.Equal([element], Defaultability.ZeroNeeded(wrapper));
        Assert.True(Defaultability.HasDefault(Construct(wrapper, shapes.String)));
        Assert.False(Defaultability.HasDefault(Construct(wrapper, shapes.Connection())));
    }

    [Fact]
    public void TupleNewtype_ExpandsTuplesIntroducedBySubstitution()
    {
        var clone = new TupleNewtype("Wrap", "Probe", new Scope(null), null);
        _ = Slot(clone, "Item1", Parameter(clone));

        Assert.True(Defaultability.HasDefault(Construct(clone, new TupleType([shapes.String, shapes.Inner()]))));
        Assert.False(Defaultability.HasDefault(Construct(clone, new TupleType([shapes.String, shapes.Connection()]))));
    }

    [Fact]
    public void TupleNewtype_PropagatesWitnessesAndCyclesThroughTupleArguments()
    {
        var clone = new TupleNewtype("Wrap", "Probe", new Scope(null), null);
        _ = Slot(clone, "Item1", Parameter(clone));
        var owner = shapes.Type("Holder");
        var parameter = Parameter(owner);
        _ = Slot(owner, "Pair", Construct(clone, new TupleType([shapes.String, parameter])));

        Assert.Equal([parameter], Defaultability.ZeroNeeded(owner));

        var recursive = shapes.Type("Recursive");
        _ = Slot(recursive, "Pair", Construct(clone, new TupleType([shapes.String, recursive])));
        Assert.False(Defaultability.HasDefault(recursive));
    }

    [Fact]
    public void TupleNewtype_NestedElementsRequireTheClosedArgumentsDefault()
    {
        var clone = new TupleNewtype("Wrap", "Probe", new Scope(null), null);
        var parameter = Parameter(clone);
        _ = Slot(clone, "Item1", new TupleType([shapes.Integer, new TupleType([parameter, shapes.String])]));

        Assert.Equal([parameter], Defaultability.ZeroNeeded(clone));
        Assert.True(Defaultability.HasDefault(Construct(clone, shapes.Inner())));
        Assert.False(Defaultability.HasDefault(Construct(clone, shapes.Connection())));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ADependentClosingNeedsASlotValueToHaveADefault(bool isStruct)
    {
        var slots = new HandBuiltSlots();
        var type = HandBuiltSlots.Generic(shapes.Type("Tag", isStruct), "N", slots.Int);

        Assert.False(Defaultability.HasDefault(Construct(type, UnknownType.Instance)));
        Assert.False(Defaultability.HasDefault(Construct(type, new UnknownValueType(slots.Int))));
        Assert.True(Defaultability.HasDefault(Construct(type, slots.Literal(4))));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnImplicitConstructorNeedsADefaultForItsClosedFieldType(bool isStruct)
    {
        var slots = new HandBuiltSlots();
        var tag = HandBuiltSlots.Generic(shapes.Type("Tag", isStruct), "N", slots.Int);
        var box = shapes.Box();

        Assert.False(Defaultability.HasImplicitConstructor(Construct(box, Construct(tag, UnknownType.Instance))));
        Assert.True(Defaultability.HasImplicitConstructor(Construct(box, Construct(tag, slots.Literal(4)))));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TypeParameter_HasADefaultExactlyUnderItsDefaultConstraint(bool constrained)
    {
        var parameter = Parameter(shapes.Type("Maker"), defaultConstrained: constrained);

        Assert.Equal(constrained, Defaultability.HasDefault(parameter));
    }

    [Theory]
    [InlineData("intrinsic", true)]
    [InlineData("constructorless-class", true)]
    [InlineData("default-constrained-parameter", true)]
    [InlineData("connection", false)]
    [InlineData("abstract", false)]
    [InlineData("construction-of-an-intrinsic", false)]
    [InlineData("unconstrained-parameter", false)]
    public void Construction_HasTheDefaultItsDefinitionHasUnderItsArgument(string argument, bool expected)
    {
        var box = shapes.Box();

        Assert.Equal(expected, Defaultability.HasDefault(Construct(box, Argument(argument))));
    }

    [Theory]
    [InlineData("native-base", true, true)]
    [InlineData("native-base", false, false)]
    [InlineData("native-base-with-no-storage", false, true)]
    [InlineData("ordinary", true, true)]
    [InlineData("ordinary", false, false)]
    [InlineData("explicit-constructor", true, false)]
    public void ImplicitConstructor_RequiresTheClosedStorageDefaultsEvenOverANativeBase(string shape, bool defaultableArgument, bool available)
    {
        var holder = shape == "native-base-with-no-storage" ? shapes.Type("Holder") : shapes.Box(name: "Holder");

        if(shape == "native-base-with-no-storage")
        {
            _ = Parameter(holder);
        }

        if(shape.StartsWith("native-base", StringComparison.Ordinal))
        {
            var native = shapes.Type("Native");
            native.Assembly = MistAssembly.Ambient;
            _ = Constructor(native);
            holder.BaseType = native;
        }
        else if(shape == "explicit-constructor")
        {
            _ = Constructor(holder, shapes.Integer);
        }

        var closed = Construct(holder, defaultableArgument ? shapes.Inner() : shapes.Connection());

        Assert.Equal(available, Defaultability.HasImplicitConstructor(closed));

        if(shape.StartsWith("native-base", StringComparison.Ordinal))
        {
            Assert.False(Defaultability.HasDefault(closed));
        }
    }

    [Fact]
    public void OpenDefinition_IsDefaultableForSomeArgumentAndJudgedPerInstantiation()
    {
        var box = shapes.Box();

        Assert.True(Defaultability.IsDefaultable(box));
        Assert.True(Defaultability.HasDefault(Construct(box, shapes.Integer)));
        Assert.False(Defaultability.HasDefault(Construct(box, shapes.Connection())));
    }

    [Fact]
    public void NestedConstructionOfOneDefinition_IsNotACycle()
    {
        var box = shapes.Box();

        Assert.True(Defaultability.HasDefault(Construct(box, Construct(box, shapes.Inner()))));
    }

    [Theory]
    [InlineData("intrinsic", true)]
    [InlineData("connection", false)]
    [InlineData("holder-parameter", true)]
    public void SlotOfAConstruction_IsAnsweredUnderItsArgumentAndLeftOpenOverTheHoldersParameter(string argument, bool answered)
    {
        var box = shapes.Box();
        var holder = shapes.Type("Holder");
        var filled = argument == "holder-parameter" ? Parameter(holder, "U") : Argument(argument);
        var slot = Slot(holder, "Held", Construct(box, filled));

        Assert.Equal(answered, Defaultability.StorageHasDefault(holder, Assert.Single(InstanceStorage.Of(holder))));
        Assert.Equal(answered ? [] : [slot], Defaultability.StorageWithoutDefault(holder).Select(storage => storage.Field));
    }

    [Theory]
    [InlineData("constructorless", "intrinsic", false, true)]
    [InlineData("constructor-and-a-block", "intrinsic", false, true)]
    [InlineData("constructor-and-a-block", "intrinsic", true, true)]
    [InlineData("constructor", "intrinsic", false, false)]
    [InlineData("constructorless", "connection", false, false)]
    [InlineData("constructor-and-a-block", "connection", true, false)]
    public void ConstructedBase_IsJudgedUnderItsArgumentsAsAMistBaseIs(string shape, string argument, bool isStruct, bool defaultable)
    {
        var baseType = Construct(shapes.Box(shape, isStruct), Argument(argument));
        var derived = shapes.Type("IntBox", isStruct, baseType);

        Assert.Equal(defaultable, Defaultability.IsDefaultable(derived));
        Assert.Equal(defaultable ? null : baseType, Defaultability.BaseWithoutDefault(derived));
    }

    [Fact]
    public void ConstructedIntrinsicBase_LeavesTheDerivedTypeNonDefaultableWithoutNamingTheBase()
    {
        var derived = shapes.Type("Bag", baseType: (ConstructedType)Argument("construction-of-an-intrinsic"));

        Assert.False(Defaultability.IsDefaultable(derived));
        Assert.Null(Defaultability.BaseWithoutDefault(derived));
    }

    [Theory]
    [InlineData("itself", false)]
    [InlineData("itself-over-a-growing-argument", false)]
    [InlineData("itself-through-an-argument-its-holder-never-zeroes", true)]
    public void DeclarationReachingItsOwnDefinition_HasNoDefaultForAnyArgument(string shape, bool defaultable)
    {
        var node = shapes.Type("Node");
        var parameter = Parameter(node);
        IMistType next = shape switch
        {
            "itself" => Construct(node, parameter),
            "itself-over-a-growing-argument" => Construct(node, Construct(shapes.Box(), parameter)),
            _ => Construct(Tag(), Construct(node, parameter)),
        };
        _ = Slot(node, "Next", next);

        Assert.Equal(defaultable, Defaultability.IsDefaultable(node));
        Assert.Equal(defaultable, Defaultability.HasDefault(Construct(node, shapes.Integer)));
    }

    [Theory]
    [InlineData("slot", "T")]
    [InlineData("initialized-slot", "")]
    [InlineData("through-a-construction", "T")]
    [InlineData("through-an-argument-never-zeroed", "")]
    [InlineData("through-a-base", "T")]
    [InlineData("through-a-nested-declaration", "T")]
    public void ZeroNeeded_NamesTheParametersWhoseZeroTheDefaultReads(string shape, string expected)
    {
        var box = shapes.Box();
        var holder = shapes.Type("Holder");
        var parameter = Parameter(holder);

        switch(shape)
        {
            case "slot":
                _ = Slot(holder, "Held", parameter);
                break;
            case "initialized-slot":
                _ = Slot(holder, "Held", parameter, HandBuiltModel.Literal(parameter));
                break;
            case "through-a-construction":
                _ = Slot(holder, "Held", Construct(box, parameter));
                break;
            case "through-a-nested-declaration":
                var nested = new StructType("Nested", "Probe", new Scope(null), holder, null);
                _ = Slot(nested, "Held", parameter);
                _ = Slot(holder, "Held", nested);
                break;
            case "through-an-argument-never-zeroed":
                _ = Slot(holder, "Held", Construct(Tag(), parameter));
                break;
            default:
                holder.BaseType = Construct(box, parameter);
                break;
        }

        Assert.Equal(expected, string.Concat(Defaultability.ZeroNeeded(holder).Select(needed => needed.Name)));
    }

    [Fact]
    public void AnsweredThrough_NamesTheDefinitionOfAConstruction()
    {
        var box = shapes.Box();
        var holder = shapes.Type("Holder");
        _ = Slot(holder, "Held", Construct(box, shapes.Connection()));

        Assert.Same(box, Defaultability.AnsweredThrough(holder, Assert.Single(InstanceStorage.Of(holder))));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TupleStorageRequiresEveryElementsDefault(bool available)
    {
        var owner = shapes.Type("Owner", isStruct: true);
        var parameter = Parameter(owner);
        _ = Slot(owner, "Pair", new TupleType([parameter, shapes.Integer]));
        var argument = available ? shapes.Inner() : shapes.Connection();

        Assert.Equal(available, Defaultability.HasDefault(Construct(owner, argument)));
        Assert.Equal([parameter], Defaultability.ZeroNeeded(owner));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ATupleHasADefaultExactlyWhereItsStorageDoes(bool available)
    {
        var tuple = new TupleType([shapes.Integer, available ? shapes.Inner() : shapes.Connection()]);
        var owner = shapes.Type("Owner", isStruct: true);
        _ = Slot(owner, "Pair", tuple);

        Assert.Equal(available, Defaultability.HasDefault(tuple));
        Assert.Equal(available, Defaultability.HasDefault(owner));
    }

    [Fact]
    public void RecursionThroughTupleStorageHasNoDefault()
    {
        var owner = shapes.Type("Owner", isStruct: true);
        _ = Slot(owner, "Pair", new TupleType([shapes.Integer, owner]));

        Assert.False(Defaultability.HasDefault(owner));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ASiblingNestedTypeNeedsTheZeroOfTheEnclosingParameter(bool isStruct)
    {
        var outer = shapes.Type("Outer");
        var parameter = Parameter(outer);
        var cell = Nested(outer, "Cell", isStruct);
        _ = Slot(cell, "Item", parameter);
        var direct = Nested(outer, "Direct", isStruct: true);
        _ = Slot(direct, "Held", cell);
        var through = Nested(outer, "Through", isStruct: true);
        _ = Slot(through, "Held", new TupleType([Construct(shapes.Box(isStruct: true), cell), shapes.Integer]));

        Assert.Equal([parameter], Defaultability.ZeroNeeded(direct));
        Assert.Equal([parameter], Defaultability.ZeroNeeded(through));
    }

    [Theory]
    [InlineData("tuple")]
    [InlineData("newtype")]
    [InlineData("box")]
    [InlineData("optional")]
    public void StorageThatSpreadsAPackHasADefaultWhereEveryElementItNeedsHas(string storage)
    {
        var owner = shapes.Type("Owner", isStruct: true);
        var pack = Pack(owner);
        var tuple = new TupleType([shapes.Integer, new SpreadType(pack)]);
        _ = Slot(owner, "Held", storage switch
        {
            "newtype" => Construct(Row(), new LiftedType(shapes.Integer, new TypePackValue([new SpreadType(pack)]))),
            "box" => Construct(shapes.Box(isStruct: true), tuple),
            "optional" => new UnionType([tuple, new ClassType("Void", "Standard", null, null, null)]),
            _ => tuple,
        });

        Assert.True(Defaultability.IsDefaultable(owner));
        Assert.Equal(storage == "optional" ? [] : [pack], Defaultability.ZeroNeeded(owner));
        Assert.True(Defaultability.HasDefault(Construct(owner, Closing(shapes.Integer, shapes.String))));
        Assert.Equal(storage == "optional", Defaultability.HasDefault(Construct(owner, Closing(shapes.Integer, shapes.Connection()))));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AVariadicTupleNewtypeHasADefaultExactlyWhenEveryElementHas(bool available)
    {
        var row = Construct(Row(), Closing(shapes.Integer, available ? shapes.Inner() : shapes.Connection()));

        Assert.Equal(available, Defaultability.HasDefault(row));
        Assert.Equal(available, Defaultability.HasDefault(Construct(shapes.Box(), row)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnOpenSpreadHasElementDefaultsUnderThePacksDefaultConstraint(bool constrained)
    {
        var pack = Pack(shapes.Type("Owner"));
        if(constrained)
        {
            pack.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Default));
        }

        var row = Construct(Row(), Closing(new SpreadType(pack)));

        Assert.Equal(constrained, Defaultability.HasDefault(row));
        Assert.True(Defaultability.IsDefaultable(Row()));
    }

    private LiftedType Closing(params IMistType[] elements)
    {
        return new LiftedType(shapes.Integer, new TypePackValue([.. elements]));
    }

    private static TupleNewtype Row()
    {
        var row = new TupleNewtype("Row<>", "Probe", null, null);
        row.Shape = new TupleType([new SpreadType(Pack(row))]);
        return row;
    }

    private static TypeParameter Pack(ConcreteType owner)
    {
        var pack = new TypeParameter("Ts", 0, owner.Scope, owner) { PackKind = TypePackKind.Unbracketed };
        owner.TypeParametersList.Add(pack);
        return pack;
    }

    private static ConcreteType Nested(ConcreteType outer, string name, bool isStruct)
    {
        return isStruct ? new StructType(name, "Probe", new Scope(null), outer, null) : new ClassType(name, "Probe", new Scope(null), outer, null);
    }

    private IMistType Argument(string kind)
    {
        return kind switch
        {
            "intrinsic" => shapes.Integer,
            "constructorless-class" => shapes.Inner(),
            "connection" => shapes.Connection(),
            "abstract" => new AbstractType("IShape", "Probe", new Scope(null), null, null),
            "construction-of-an-intrinsic" => Construct(IntrinsicList(), shapes.Integer),
            "default-constrained-parameter" => Parameter(shapes.Type("Maker"), defaultConstrained: true),
            _ => Parameter(shapes.Type("Maker")),
        };
    }

    private ConcreteType IntrinsicList()
    {
        var list = shapes.Type("List", isIntrinsic: true);
        _ = Parameter(list);
        return list;
    }

    private ConcreteType Tag()
    {
        var tag = shapes.Type("Tag");
        _ = Parameter(tag);
        _ = Slot(tag, "Count", shapes.Integer);
        return tag;
    }
}