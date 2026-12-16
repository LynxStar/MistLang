using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Construction;

/// <summary>
/// Stampability judges a tuple by its element types and every other caller gates on value storage
/// before asking, so these layouts are pinned here: a tuple slot is named by its storage position,
/// variadics Requirement 9.4 expands a spread into one element per pack element in order, and only a
/// struct or tuple has storage to describe. The named-tuple unwrap is held by LocalStorageFlowTests.
/// </summary>
[Trait("Tier", "1")]
public sealed class ValueStorageDecisionTests
{
    [Fact]
    public void ATupleIsLaidOutByPosition()
    {
        var integer = HandBuiltModel.Struct("Int32");
        var owner = HandBuiltModel.Class("Owner");
        var tuple = new TupleType([integer, owner]);

        var layout = ValueStorage.Describe(tuple);

        Assert.True(layout.IsComplete);
        Assert.Null(layout.BaseType);
        Assert.Collection(layout.Fields,
            first => AssertSlot(first, "Item1", integer, tuple.PositionalFields[0], 0),
            second => AssertSlot(second, "Item2", owner, tuple.PositionalFields[1], 1));
    }

    [Fact]
    public void AFixedPackSpreadExpandsIntoOneIndexedSlotPerElement()
    {
        var pack = Pack(length: 2);
        var owner = HandBuiltModel.Class("Owner");
        var tuple = new TupleType([new SpreadType(pack), owner]);

        var layout = ValueStorage.Describe(tuple);

        Assert.True(layout.IsComplete);
        Assert.Collection(layout.Fields,
            first => AssertSlot(first, "Item1", pack.ElementAt(0), null, 0),
            second => AssertSlot(second, "Item2", pack.ElementAt(1), null, 1),
            third => AssertSlot(third, "Item3", owner, tuple.PositionalFields[1], 2));
    }

    [Fact]
    public void AnUnboundedPackSpreadLeavesLaterElementsWithoutAStorageIndex()
    {
        var integer = HandBuiltModel.Struct("Int32");
        var owner = HandBuiltModel.Class("Owner");
        var tuple = new TupleType([integer, new SpreadType(Pack(length: null)), owner]);

        var layout = ValueStorage.Describe(tuple);

        Assert.False(layout.IsComplete);
        Assert.Collection(layout.Fields,
            first => AssertSlot(first, "Item1", integer, tuple.PositionalFields[0], 0),
            last => AssertSlot(last, tuple.PositionalFields[2].Name, owner, tuple.PositionalFields[2], null));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AStructsFieldsAreSubstitutedOnlyThroughAConstructedReceiver(bool constructed)
    {
        var box = HandBuiltModel.Struct("Box<>");
        var parameter = new TypeParameter("T", 0, box.Scope, box);
        box.TypeParametersList.Add(parameter);
        var item = new Field("item", parameter, OwnershipKind.Unrestricted, new MemberModifiers()) { DeclaringType = box };
        box.FieldsList.Add(item);
        var integer = HandBuiltModel.Struct("Int32");

        var layout = ValueStorage.Describe(constructed ? new ConstructedType(box, [integer]) : box);

        Assert.True(layout.IsComplete);
        Assert.Null(layout.BaseType);
        Assert.Collection(layout.Fields,
            only => AssertSlot(only, "item", constructed ? integer : parameter, item, null));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AClassHasNoDescribedStorageEvenWithInstanceFields(bool constructed)
    {
        var holder = HandBuiltModel.Class("Holder<>", HandBuiltModel.Class("Base"));
        var parameter = new TypeParameter("T", 0, holder.Scope, holder);
        holder.TypeParametersList.Add(parameter);
        holder.FieldsList.Add(new Field("item", parameter, OwnershipKind.Unrestricted, new MemberModifiers()) { DeclaringType = holder });

        var layout = ValueStorage.Describe(constructed ? new ConstructedType(holder, [HandBuiltModel.Struct("Int32")]) : holder);

        Assert.False(layout.IsComplete);
        Assert.Empty(layout.Fields);
        Assert.Null(layout.BaseType);
    }

    private static TypeParameter Pack(int? length)
    {
        return new TypeParameter("Ts", 0, new Scope(null), null)
        {
            PackKind = TypePackKind.Unbracketed,
            PackLength = length,
        };
    }

    private static void AssertSlot(StorageField slot, string name, IMistType type, IField? field, int? index)
    {
        Assert.Equal(name, slot.Name);
        Assert.Same(type, slot.Type);
        Assert.Same(field, slot.Field);
        Assert.Equal(index, slot.TupleElementIndex);
    }
}