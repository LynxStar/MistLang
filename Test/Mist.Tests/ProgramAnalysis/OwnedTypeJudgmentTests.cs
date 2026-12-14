using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class OwnedTypeJudgmentTests
{
    private readonly StructType int32 = Intrinsic(new StructType("Int32", "Standard", new Scope(null), null, null), owned: true, readOnly: true);
    private readonly ClassType text = Intrinsic(new ClassType("String", "Standard", new Scope(null), null, null), owned: true, readOnly: true);
    private readonly ClassType list = new("List<>", "System.Collections.Generic", new Scope(null), null, null) { Modifiers = DeclarationFragments.Public };
    private readonly StructType nothing = new("Void", "Standard", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>()) { Modifiers = DeclarationFragments.Public };
    private readonly ClassType engine;
    private readonly ClassType counter;

    public OwnedTypeJudgmentTests()
    {
        engine = Class("Engine", new MemberModifiers { IsOwned = true });
        Hold(engine, "Rpm", int32);
        counter = Class("Counter", default);
        Hold(counter, "Count", int32);
        _ = DeclarationFragments.Parameter(list, list.Scope, "T");
    }

    [Theory]
    [InlineData("int")]
    [InlineData("string")]
    [InlineData("readonly-owned-struct")]
    [InlineData("owned-struct-holding-a-copyable-struct")]
    public void AnUnchangeableOwnedTypeIsCopyableAndNoOwnedValue(string shape)
    {
        var type = Of(shape);
        var clones = new CloneDerivation([]);

        Assert.True(OwnedTypes.IsOwnedType(type, clones));
        Assert.True(OwnedTypes.IsCopyable(type, clones));
        Assert.False(OwnedTypes.IsOwnedValue(type, clones));
    }

    [Theory]
    [InlineData("engine")]
    [InlineData("subclass")]
    [InlineData("subclass-of-constructed")]
    [InlineData("constructed")]
    [InlineData("optional")]
    [InlineData("tuple")]
    [InlineData("named-tuple")]
    [InlineData("linear-struct")]
    [InlineData("affine-struct")]
    [InlineData("dropping-struct")]
    [InlineData("owned-struct-holding-a-dropping-struct")]
    [InlineData("readonly-owned-class-holding-a-dropping-struct")]
    [InlineData("newtype")]
    [InlineData("newtype-clone")]
    [InlineData("alias")]
    [InlineData("refinement")]
    [InlineData("owned-parameter")]
    [InlineData("array")]
    [InlineData("linear-parameter")]
    [InlineData("affine-parameter")]
    [InlineData("value-task")]
    [InlineData("recursive")]
    [InlineData("optional-linear-struct")]
    [InlineData("tuple-of-linear-struct-and-int")]
    public void AnOwnedTypeThatIsNotCopyableIsAnOwnedValue(string shape)
    {
        var type = Of(shape);
        var clones = new CloneDerivation(Declared());

        Assert.True(OwnedTypes.IsOwnedType(type, clones));
        Assert.False(OwnedTypes.IsCopyable(type, clones));
        Assert.True(OwnedTypes.IsOwnedValue(type, clones));
    }

    [Theory]
    [InlineData("counter")]
    [InlineData("optional-int")]
    [InlineData("tuple-of-int-and-list")]
    [InlineData("unconstrained-parameter")]
    [InlineData("relevant-parameter")]
    [InlineData("relevant-class")]
    [InlineData("task")]
    [InlineData("abstract")]
    [InlineData("owned-abstract")]
    [InlineData("function")]
    [InlineData("void")]
    [InlineData("optional-readonly-owned-struct")]
    [InlineData("tuple-of-int-and-readonly-owned-struct")]
    [InlineData("optional-counter")]
    public void AnOrdinaryTypeIsNeitherOwnedNorAnOwnedValue(string shape)
    {
        var type = Of(shape);
        var clones = new CloneDerivation(Declared());

        Assert.False(OwnedTypes.IsOwnedType(type, clones));
        Assert.False(OwnedTypes.IsOwnedValue(type, clones));
    }

    [Theory]
    [InlineData("newtype-int")]
    [InlineData("newtype-clone-int")]
    [InlineData("alias-int")]
    [InlineData("refinement-int")]
    public void ANewtypeAliasOrRefinementOfIntIsCopyable(string shape)
    {
        var type = Of(shape);
        var clones = new CloneDerivation([]);

        Assert.True(OwnedTypes.IsOwnedType(type, clones));
        Assert.True(OwnedTypes.IsCopyable(type, clones));
        Assert.False(OwnedTypes.IsOwnedValue(type, clones));
    }

    [Fact]
    public void AnUnchangeableTypeWithASynthesizedDropIsNotCopyable()
    {
        var seal = Struct("Seal", new MemberModifiers { IsReadonly = true, Discipline = SubstructuralDiscipline.Relevant });
        Hold(seal, "Id", int32);
        _ = DeclarationFragments.Method(seal, "Drop", nothing);
        var holder = Struct("Holder", new MemberModifiers { IsReadonly = true, Discipline = SubstructuralDiscipline.Relevant });
        Hold(holder, "Inner", seal);
        var plain = Struct("Plain", new MemberModifiers { IsReadonly = true, Discipline = SubstructuralDiscipline.Relevant });
        Hold(plain, "Id", int32);
        var clones = new CloneDerivation([seal, holder, plain]);

        Assert.Equal(CloneKind.Unchangeable, clones.Judge(holder).Kind);
        Assert.False(OwnedTypes.IsCopyable(holder, clones));
        Assert.True(OwnedTypes.IsCopyable(plain, clones));
    }

    [Theory]
    [InlineData("optional-owned-struct")]
    [InlineData("union-of-owned-structs")]
    [InlineData("tuple-of-owned-struct-and-int")]
    [InlineData("union-of-owned-struct-and-counter")]
    [InlineData("tuple-of-owned-struct-and-list")]
    [InlineData("tuple-of-optional-owned-struct-and-counter")]
    [InlineData("alias-of-tuple-of-owned-struct-and-list")]
    [InlineData("newtype-of-union-of-owned-struct-and-counter")]
    public void ALendableCompositeTakesATierAndIsJudgedOrdinaryEverywhereElse(string shape)
    {
        var type = Of(shape);
        var clones = new CloneDerivation(Declared());

        Assert.True(OwnedTypes.TakesTier(type, clones));
        Assert.True(OwnedTypes.IsLendableComposite(type, clones));
        Assert.False(OwnedTypes.IsOwnedType(type, clones));
        Assert.False(OwnedTypes.IsOwnedValue(type, clones));
    }

    [Theory]
    [InlineData("engine", true)]
    [InlineData("owned-struct", true)]
    [InlineData("optional", true)]
    [InlineData("counter", false)]
    [InlineData("optional-int", false)]
    [InlineData("optional-readonly-owned-struct", false)]
    [InlineData("tuple-of-int-and-list", false)]
    public void ATierIsTakenByAnOwnedTypeAndByNothingOrdinary(string shape, bool takes)
    {
        Assert.Equal(takes, OwnedTypes.TakesTier(Of(shape), new CloneDerivation(Declared())));
    }

    [Theory]
    [InlineData("optional-linear-struct")]
    [InlineData("tuple-of-owned-struct-and-engine")]
    [InlineData("optional-readonly-owned-struct")]
    [InlineData("tuple-of-int-and-list")]
    [InlineData("owned-struct")]
    public void ACompositeWithAnOwnedValueOrNoMutableOwnedStructIsNoLendableComposite(string shape)
    {
        Assert.False(OwnedTypes.IsLendableComposite(Of(shape), new CloneDerivation(Declared())));
    }

    [Theory]
    [InlineData("optional-owned-struct", true)]
    [InlineData("tuple-of-owned-struct-and-int", true)]
    [InlineData("union-of-owned-struct-and-counter", false)]
    [InlineData("tuple-of-union-of-owned-struct-and-counter-and-int", false)]
    public void AnOwnedTypeHoldsALendableCompositeOnlyWhereItHoldsEveryMember(string shape, bool holdable)
    {
        Assert.Equal(holdable, OwnedTypes.Holdable(Of(shape), new CloneDerivation(Declared())));
    }

    [Fact]
    public void AChangeableOrdinaryTypeIsNotCopyable()
    {
        Assert.False(OwnedTypes.IsCopyable(counter, new CloneDerivation([counter])));
    }

    private IMistType Of(string shape)
    {
        return shape switch
        {
            "int" => int32,
            "string" => text,
            "readonly-owned-struct" => Holding(Struct("Point", new MemberModifiers { IsOwned = true, IsReadonly = true }), int32),
            "engine" => engine,
            "subclass" => Derived(engine),
            "subclass-of-constructed" => Derived(new ConstructedType(OwnedBox(), [int32])),
            "constructed" => new ConstructedType(OwnedBox(), [int32]),
            "optional" => new UnionType([engine, nothing]),
            "tuple" => new TupleType([int32, engine]),
            "named-tuple" => new NamedTupleType(new TupleType([int32, engine]), ["count", "engine"]),
            "linear-struct" => Holding(Struct("Ticket", new MemberModifiers { Discipline = SubstructuralDiscipline.Linear }), int32),
            "affine-struct" => Holding(Struct("Ticket", new MemberModifiers { Discipline = SubstructuralDiscipline.Affine }), int32),
            "dropping-struct" => Dropping(Holding(Struct("Lease", new MemberModifiers { IsOwned = true, IsReadonly = true }), int32)),
            "owned-struct-holding-a-copyable-struct" => Holding(Struct("Pair", new MemberModifiers { IsOwned = true }), Of("readonly-owned-struct")),
            "owned-struct-holding-a-dropping-struct" => Holding(Struct("Wrap", new MemberModifiers { IsOwned = true }), Of("dropping-struct")),
            "readonly-owned-class-holding-a-dropping-struct" => Holding(Class("Cache", new MemberModifiers { IsOwned = true, IsReadonly = true }), Of("dropping-struct")),
            "newtype" => Newtype("Motor", engine),
            "newtype-clone" => Clone("Motor", engine),
            "alias" => Alias("Motor", engine),
            "refinement" => new RefinedType(engine, HandBuiltModel.Node()),
            "owned-parameter" => Parameter(TypeParameterConstraintKind.Owned),
            "linear-parameter" => Parameter(TypeParameterConstraintKind.Linear),
            "affine-parameter" => Parameter(TypeParameterConstraintKind.Affine),
            "value-task" => new ConstructedType(Task("ValueTask<>", SubstructuralDiscipline.Linear), [int32]),
            "recursive" => Recursive(),
            "counter" => counter,
            "optional-int" => new UnionType([int32, nothing]),
            "optional-owned-struct" => new UnionType([Of("owned-struct"), nothing]),
            "union-of-owned-structs" => new UnionType([Of("owned-struct"), Holding(Struct("Meter", new MemberModifiers { IsOwned = true }), int32)]),
            "tuple-of-owned-struct-and-int" => new TupleType([Of("owned-struct"), int32]),
            "optional-linear-struct" => new UnionType([Of("linear-struct"), nothing]),
            "tuple-of-linear-struct-and-int" => new TupleType([Of("linear-struct"), int32]),
            "optional-readonly-owned-struct" => new UnionType([Of("readonly-owned-struct"), nothing]),
            "tuple-of-int-and-readonly-owned-struct" => new TupleType([int32, Of("readonly-owned-struct")]),
            "optional-counter" => new UnionType([counter, nothing]),
            "union-of-owned-struct-and-counter" => new UnionType([Of("owned-struct"), counter]),
            "tuple-of-owned-struct-and-list" => new TupleType([Of("owned-struct"), new ConstructedType(list, [int32])]),
            "tuple-of-optional-owned-struct-and-counter" => new TupleType([Of("optional-owned-struct"), counter]),
            "alias-of-tuple-of-owned-struct-and-list" => Alias("Reading", Of("tuple-of-owned-struct-and-list")),
            "newtype-of-union-of-owned-struct-and-counter" => Newtype("Slot", Of("union-of-owned-struct-and-counter")),
            "tuple-of-owned-struct-and-engine" => new TupleType([Of("owned-struct"), engine]),
            "tuple-of-union-of-owned-struct-and-counter-and-int" => new TupleType([Of("union-of-owned-struct-and-counter"), int32]),
            "owned-struct" => Holding(Struct("Gauge", new MemberModifiers { IsOwned = true }), int32),
            "tuple-of-int-and-list" => new TupleType([int32, new ConstructedType(list, [int32])]),
            "unconstrained-parameter" => Parameter(null),
            "relevant-parameter" => Parameter(TypeParameterConstraintKind.Relevant),
            "relevant-class" => Class("Guard", new MemberModifiers { Discipline = SubstructuralDiscipline.Relevant }),
            "task" => new ConstructedType(Task("Task<>", SubstructuralDiscipline.Relevant), [int32]),
            "array" => new ConstructedType(Intrinsic(new ClassType("Array<,>", "Standard", new Scope(null), null, null), owned: false, readOnly: false), [engine, new LiftedType(int32, 3L)]),
            "abstract" => new AbstractType("IEngine", "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>()) { Modifiers = DeclarationFragments.Public },
            "owned-abstract" => new AbstractType("IEngine", "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>()) { Modifiers = DeclarationFragments.Public with { IsOwned = true } },
            "function" => new FunctionType([int32], engine),
            "void" => nothing,
            "newtype-int" => Newtype("Meters", int32),
            "newtype-clone-int" => Clone("Meters", int32),
            "alias-int" => Alias("Meters", int32),
            "refinement-int" => new RefinedType(int32, HandBuiltModel.Node()),
            _ => throw new ArgumentOutOfRangeException(nameof(shape)),
        };
    }

    private List<MistType> Declared()
    {
        return [engine, counter];
    }

    private static T Intrinsic<T>(T type, bool owned, bool readOnly) where T : ConcreteType
    {
        type.Modifiers = DeclarationFragments.Public with { IsIntrinsic = true, IsOwned = owned, IsReadonly = readOnly };
        return type;
    }

    private static ClassType Class(string name, MemberModifiers modifiers)
    {
        return new ClassType(name, "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>())
        {
            Modifiers = modifiers with { Accessibility = Accessibility.Public },
        };
    }

    private static StructType Struct(string name, MemberModifiers modifiers)
    {
        return new StructType(name, "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>())
        {
            Modifiers = modifiers with { Accessibility = Accessibility.Public },
        };
    }

    private static ConcreteType Holding(ConcreteType type, IMistType held)
    {
        Hold(type, "Id", held);
        return type;
    }

    private ConcreteType Dropping(ConcreteType type)
    {
        _ = DeclarationFragments.Method(type, "Drop", nothing);
        return type;
    }

    private static ClassType Derived(IMistType baseType)
    {
        var derived = Class("Turbo", default);
        derived.BaseType = (MistType)baseType;
        return derived;
    }

    private ClassType OwnedBox()
    {
        var box = Class("Box<>", new MemberModifiers { IsOwned = true });
        Hold(box, "Value", DeclarationFragments.Parameter(box, box.Scope, "T"));
        Hold(box, "Count", int32);
        return box;
    }

    private static Newtype Newtype(string name, IMistType source)
    {
        return new Newtype(name, "Probe", new Scope(null), null, DeclarationFragments.At<NewtypeDeclarationNode>()) { SourceType = source };
    }

    private static ConcreteType Clone(string name, ConcreteType source)
    {
        ConcreteType clone = source is StructType
            ? new StructType(name, "Probe", new Scope(null), null, source.DeclarationNode)
            : new ClassType(name, "Probe", new Scope(null), null, source.DeclarationNode);
        clone.Modifiers = source.Modifiers;
        clone.CloneSource = source;
        clone.CloneSourceType = source;
        return clone;
    }

    private static TypeAlias Alias(string name, IMistType aliased)
    {
        return new TypeAlias(name, "Probe", new Scope(null), null, DeclarationFragments.At<TypeAliasDeclarationNode>()) { AliasedType = aliased };
    }

    private static TypeParameter Parameter(TypeParameterConstraintKind? constraint)
    {
        var holder = Class("Holder<>", default);
        var parameter = DeclarationFragments.Parameter(holder, holder.Scope, "T");
        if(constraint is { } kind)
        {
            parameter.ConstraintsList.Add(new KeywordConstraint(kind));
        }

        return parameter;
    }

    private static ClassType Task(string name, SubstructuralDiscipline discipline)
    {
        var task = Intrinsic(new ClassType(name, "Standard", new Scope(null), null, null), owned: false, readOnly: false);
        task.Modifiers = task.Modifiers with { Discipline = discipline };
        _ = DeclarationFragments.Parameter(task, task.Scope, "TResult");
        return task;
    }

    private ClassType Recursive()
    {
        var node = Class("Node", new MemberModifiers { IsOwned = true });
        Hold(node, "Next", new UnionType([node, nothing]));
        Hold(node, "Value", int32);
        return node;
    }

    private static void Hold(ConcreteType holder, string name, IMistType type)
    {
        holder.FieldsList.Add(new Field(name, type, OwnershipKind.Unrestricted, DeclarationFragments.Public) { DeclaringType = holder });
    }
}