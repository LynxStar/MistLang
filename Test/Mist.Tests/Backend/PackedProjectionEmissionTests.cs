using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class PackedProjectionEmissionTests
{
    private readonly StructType number = new("Int32", "Standard", null, null, null)
    {
        Modifiers = new MemberModifiers { IsIntrinsic = true },
    };

    [Theory]
    [InlineData("assign")]
    [InlineData("compound")]
    [InlineData("increment")]
    [InlineData("swap")]
    [InlineData("replace")]
    [InlineData("take")]
    public void ScalarProjectionWritesSelectTheAggregateAndPosition(string operation)
    {
        var (root, _) = Root();
        var target = Project(root, "Shape", number, 1);

        var emitted = Emit(Operation(operation, target));

        Assert.Contains(operation is "swap" or "replace" or "take"
            ? PackedEmitter.AccessSlotName(["C", "Shape", "Item2"])
            : PackedEmitter.PathName(["C", "Shape", "Item2"]), emitted, StringComparison.Ordinal);
        Assert.DoesNotContain("_6_Shape2", emitted, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("assign")]
    [InlineData("compound")]
    public void PropertyProjectionWritesSelectTheAggregateAndPosition(string operation)
    {
        var (root, _) = Root();
        var owner = Assert.IsType<StructType>(root.Type);
        var auto = new PropertyAccessor { IsAuto = true };
        var aggregate = new Property("Slot", new TupleType([number, number]), default) { DeclaringType = owner, DeclarationNode = HandBuiltModel.Node(), Getter = auto, Setter = auto };
        owner.PropertiesList.Add(aggregate);
        var projection = new Property("Slot2", number, default)
        {
            DeclaringType = owner,
            StorageSource = aggregate,
            StorageElementIndex = 1,
            Getter = auto,
            Setter = auto,
        };
        var target = new MemberAccessExpression(HandBuiltModel.Node(), root, projection.Name, number,
            member: new PropertyResult(projection, owner, []));

        var emitted = Emit(Operation(operation, target));

        Assert.Contains(PackedEmitter.PathName(["C", "Slot", "Item2"]), emitted, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NestedProjectionsKeepEveryAggregateBeforeADeeperField(bool exchange)
    {
        var (root, _) = Root();
        var inner = HandBuiltModel.Struct("Inner");
        var leaf = Declare(inner, "X", number);
        var bag = HandBuiltModel.Struct("Bag");
        var outer = Project(root, "Shape", bag, 0);
        var projected = Project(outer, "Part", inner, 1);
        var target = Access(projected, leaf);

        var emitted = Emit(Operation(exchange ? "replace" : "assign", target));

        Assert.Contains(exchange ? PackedEmitter.AccessSlotName(["C", "Shape", "Item1", "Part", "Item2", "X"])
            : PackedEmitter.PathName(["C", "Shape", "Item1", "Part", "Item2", "X"]), emitted, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("assign")]
    [InlineData("swap")]
    [InlineData("replace")]
    [InlineData("take")]
    public void WholeCompositeProjectionsUseTheSameStoragePath(string operation)
    {
        var (root, _) = Root();
        var inner = HandBuiltModel.Struct("Inner");
        _ = Declare(inner, "X", number);
        var target = Project(root, "Shape", new TupleType([inner, number]), 0);

        var emitted = Emit(Operation(operation, target));

        Assert.Contains(operation == "assign" ? PackedEmitter.PathName(["C", "Shape", "Item1"])
            : PackedEmitter.AccessSlotName(["C", "Shape", "Item1"]), emitted, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("swap", 0)]
    [InlineData("assign", 1)]
    [InlineData("compound", 2)]
    [InlineData("replace", 3)]
    public void AFieldAfterASpreadUsesItsClosedPackedSlot(string operation, int width)
    {
        var (owner, region) = Packet();
        var parameter = new TypeParameter("Ts", 0, owner.Scope, owner) { PackKind = TypePackKind.Unbracketed };
        var tuple = new TupleType([new SpreadType(parameter), number]);
        var field = Declare(owner, "Item", tuple);
        region.Entries.Add(new PackedEntry(field, 0, HandBuiltModel.Node()));
        var target = Access(Access(Value(owner), field), tuple.PositionalFields[1]);
        var pack = new LiftedType(number, new TypePackValue([.. Enumerable.Repeat(number, width)]));

        using var closed = TypeNameEmitter.Substituting(TypeSubstitution.ForParameters([parameter], [pack]));
        var emitted = Emit(Operation(operation, target));

        string[] path = ["Item", $"Item{width + 1}"];
        Assert.Contains(operation is "swap" or "replace" ? PackedEmitter.AccessSlotName(path)
            : PackedEmitter.PathName(path), emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void AProjectionOfAPackedFieldPackIsMeasuredFromItsElement()
    {
        var (owner, region) = Packet();
        var inner = HandBuiltModel.Struct("Inner");
        var leaf = Declare(inner, "X", number);
        var pack = Declare(owner, "Item", new TupleType([number, inner]));
        region.Entries.Add(new PackedEntry(pack, 0, HandBuiltModel.Node()));
        var element = new Field("Item2", inner, default, default) { StorageSource = pack, StorageElementIndex = 1 };

        var emitted = Emit(Operation("assign", Access(Access(Value(owner), element), leaf)));

        Assert.Contains(PackedEmitter.PathName(["Item", "Item2", "X"]), emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void AProjectionOfAPackedPropertyPackIsMeasuredFromItsElement()
    {
        var (owner, region) = Packet();
        var auto = new PropertyAccessor { IsAuto = true };
        var pack = new Property("Item", new TupleType([number, number]), default) { DeclaringType = owner, DeclarationNode = HandBuiltModel.Node(), Getter = auto, Setter = auto };
        owner.PropertiesList.Add(pack);
        region.Entries.Add(new PackedEntry(pack, 0, HandBuiltModel.Node()));
        var element = new Property("Item2", number, default) { DeclaringType = owner, StorageSource = pack, StorageElementIndex = 1, Getter = auto, Setter = auto };
        var target = new MemberAccessExpression(HandBuiltModel.Node(), Value(owner), element.Name, number, member: new PropertyResult(element, owner, []));

        Assert.Contains(PackedEmitter.PathName(["Item", "Item2"]), Emit(Operation("compound", target)), StringComparison.Ordinal);
    }

    private static (StructType Owner, PackedRegion Region) Packet()
    {
        var owner = HandBuiltModel.Struct("Packet");
        var region = new PackedRegion(HandBuiltModel.Node(), true, null, null);
        owner.PackedRegions.Add(region);
        return (owner, region);
    }

    private static LocalReferenceExpression Value(StructType owner)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("value", owner));
    }

    [Fact]
    public void AnUnresolvedStoragePathIsAnInternalFailure()
    {
        var (root, _) = Root();
        var absent = new Field("Missing", number, default, default);

        _ = Assert.Throws<InvalidOperationException>(() => Emit(Operation("assign", Access(root, absent))));
    }

    private Expression Operation(string operation, Expression target)
    {
        var node = HandBuiltModel.Node();
        var value = new LocalReferenceExpression(node, new LocalVariable("other", target.Type));
        return operation switch
        {
            "assign" => new AssignmentExpression(node, target, value, target.Type),
            "compound" => new CompoundAssignmentExpression(node, target, BinaryOperatorKind.Add, value, target.Type, null, IncrementForm.None),
            "increment" => new CompoundAssignmentExpression(node, target, BinaryOperatorKind.Add, HandBuiltModel.Literal(number, 1L), target.Type, null, IncrementForm.Postfix),
            "swap" => new SwapExpression(node, target, value, target.Type),
            _ => new ReplaceExpression(node, target, value, target.Type, isTake: operation == "take"),
        };
    }

    private static (Expression Root, StructType Owner) Root()
    {
        var owner = HandBuiltModel.Struct("Packet");
        var held = Declare(owner, "C", HandBuiltModel.Struct("Bag"));
        var node = HandBuiltModel.Node();
        var region = new PackedRegion(node, true, null, null);
        owner.PackedRegions.Add(region);
        region.Entries.Add(new PackedEntry(held, 0, node));
        return (Access(new LocalReferenceExpression(node, new LocalVariable("value", owner)), held), owner);
    }

    private Expression Project(Expression receiver, string stem, IMistType element, int index)
    {
        var owner = Assert.IsType<StructType>(receiver.Type);
        var aggregate = Declare(owner, stem, new TupleType(index == 0 ? [element, number] : [number, element]));
        var projection = new Field(stem + (index + 1), element, default, default)
        {
            StorageSource = aggregate,
            StorageElementIndex = index,
        };
        return Access(receiver, projection);
    }

    private static Field Declare(StructType owner, string name, IMistType type)
    {
        var field = new Field(name, type, default, default) { DeclaringType = owner, DeclarationNode = HandBuiltModel.Node() };
        owner.FieldsList.Add(field);
        return field;
    }

    private static Expression Access(Expression receiver, Field field)
    {
        return new MemberAccessExpression(HandBuiltModel.Node(), receiver, field.Name, field.Type,
            member: new FieldResult(field, receiver.Type, []));
    }

    private static string Emit(Expression expression)
    {
        BodyEmitter.ResetTemporaries();
        return BodyEmitter.Render(expression, new DiagnosticBag());
    }
}