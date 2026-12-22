using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

/// <summary>
/// The storage <see cref="StructStamp"/> reads on a derived struct (definite-assignment Requirements 3.1 and 4.1b):
/// what its ancestors declare counts at the closing each base clause writes, and a property the derived struct
/// redeclares replaces its ancestor's.
/// </summary>
[Trait("Tier", "1")]
public sealed class StructStampInheritedStorageTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly StructType cell;

    public StructStampInheritedStorageTests()
    {
        cell = (StructType)HandBuiltSlots.Generic(HandBuiltModel.Struct("Cell<>"), "N", slots.Int);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnInheritedValueRoutedPartNeedsAStamp(bool isProperty)
    {
        using var routes = SlotRoutes.Enter(cell.TypeParametersList);
        var held = slots.Closed(cell, slots.Literal(7));
        var root = HandBuiltModel.Struct("Root");
        var derived = Derived("Derived", root);

        if(isProperty)
        {
            Declare(root, "Cell", held);
        }
        else
        {
            root.FieldsList.Add(new Field("cell", held, OwnershipKind.Unrestricted, new MemberModifiers()) { DeclaringType = root });
        }

        Assert.True(StructStamp.Stamps(derived));
        Assert.Same(held, StructStamp.HeldByValue(derived));
    }

    [Fact]
    public void AnInheritedPartIsReadAtTheClosingEachBaseClauseWrites()
    {
        using var routes = SlotRoutes.Enter(cell.TypeParametersList);
        var root = ValueRouteProbes.GenericStruct("Root<>");
        var middle = HandBuiltModel.Struct("Middle<>");
        var u = new TypeParameter("U", 0, middle.Scope, middle);
        middle.TypeParametersList.Add(u);
        middle.BaseType = slots.Closed(root, u);
        var held = slots.Closed(cell, slots.Literal(9));

        Assert.Same(held, StructStamp.HeldByValue(Derived("Leaf", slots.Closed(middle, held))));
        Assert.Null(StructStamp.HeldByValue(Derived("Plain", slots.Closed(middle, slots.Int))));
    }

    [Fact]
    public void ARedeclaredPropertyReplacesItsAncestorsStorage()
    {
        using var routes = SlotRoutes.Enter(cell.TypeParametersList);
        var root = HandBuiltModel.Struct("Root");
        Declare(root, "Cell", slots.Closed(cell, slots.Literal(7)));
        var derived = Derived("Derived", root);
        Declare(derived, "Cell", (MistType)slots.Int);

        Assert.Null(StructStamp.HeldByValue(derived));
    }

    private static StructType Derived(string name, MistType ancestor)
    {
        var derived = HandBuiltModel.Struct(name);
        derived.BaseType = ancestor;
        return derived;
    }

    private static void Declare(StructType owner, string name, MistType type)
    {
        owner.PropertiesList.Add(new Property(name, type, new MemberModifiers())
        {
            Getter = new PropertyAccessor { IsAuto = true },
            Setter = new PropertyAccessor { IsAuto = true },
        });
    }
}