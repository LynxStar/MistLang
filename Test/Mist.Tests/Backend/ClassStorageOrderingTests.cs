using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

public sealed class ClassStorageOrderingTests
{
    [Fact]
    [Trait("Tier", "1")]
    public void InEmissionOrder_InterleavesFieldsAndInitializedStaticProperties()
    {
        var owner = HandBuiltModel.Class("C");
        var integer = new GenericDefaultShapes().Integer;
        var staticMember = new MemberModifiers { IsStatic = true };
        var first = new Field("First", integer, OwnershipKind.Unrestricted, staticMember)
        {
            DeclarationNode = HandBuiltModel.Node(10),
            Initializer = HandBuiltModel.Literal(integer, 7L),
        };
        var middle = new Property("Middle", integer, staticMember)
        {
            DeclarationNode = HandBuiltModel.Node(20),
            Getter = new PropertyAccessor { IsAuto = true },
            Initializer = HandBuiltModel.Literal(integer, 15L),
        };
        var instance = new Property("Instance", integer, default)
        {
            DeclarationNode = HandBuiltModel.Node(30),
            Getter = new PropertyAccessor { IsAuto = true },
            Initializer = HandBuiltModel.Literal(integer, 0L),
        };
        var last = new Field("Last", integer, OwnershipKind.Unrestricted, staticMember)
        {
            DeclarationNode = HandBuiltModel.Node(40),
            Initializer = HandBuiltModel.Literal(integer, 1515L),
        };
        var uninitialized = new Property("Uninitialized", integer, staticMember)
        {
            DeclarationNode = HandBuiltModel.Node(50),
            Getter = new PropertyAccessor { IsAuto = true },
        };
        owner.FieldsList.AddRange([first, last]);
        owner.PropertiesList.AddRange([middle, instance, uninitialized]);

        Assert.Equal([first, middle, last], ClassStorageEmitter.InEmissionOrder(owner));
    }
}