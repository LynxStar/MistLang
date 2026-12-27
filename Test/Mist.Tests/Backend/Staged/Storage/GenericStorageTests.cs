using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.Backends.CSharpTranspiler.Staged.Storage;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend.Staged.Storage;

[Trait("Tier", "1")]
public sealed class GenericStorageTests
{
    [Fact]
    public void AStorageProjectionUsesItsOriginalMetadataName()
    {
        var source = new ClassType("List<>", "Standard", null, null, null) { StoredByTarget = true };
        var projected = new ClassType("Projected<>", "Standard", null, null, null) { ProjectionSource = source };
        var closed = new ConstructedType(projected, [HandBuiltModel.Struct("Item")]);
        var item = new CsNamed("Test", "Item");

        var storage = Assert.IsType<CsConstructed>(SuppliedTypes.Closed(closed, _ => item));

        Assert.Equal(new CsNamed("System.Collections.Generic", "List"), storage.Definition);
        Assert.Same(item, Assert.Single(storage.Arguments));
    }

    [Fact]
    public void AClosedNestedTypeKeepsItsOuterArgumentsSeparate()
    {
        var outer = HandBuiltModel.Class("Outer<>");
        var nested = new StructType("Cursor<>", "Test", null, outer, null) { Assembly = MistAssembly.Ambient };
        var enclosing = new ConstructedType(outer, [HandBuiltModel.Struct("First")]);
        var closed = new ConstructedType(nested, [HandBuiltModel.Struct("Second")], enclosing);
        var owner = new CsConstructed(new CsNamed("Test", "Outer"), [new CsNamed("Test", "First")]);
        var second = new CsNamed("Test", "Second");

        var result = Assert.IsType<CsNested>(SuppliedTypes.Closed(closed, type => type == enclosing ? owner : second));

        Assert.Same(owner, result.Owner);
        Assert.Equal("Cursor", result.Name);
        Assert.Same(second, Assert.Single(result.Arguments));
    }

    [Fact]
    public void AClosedMethodSubstitutesOwnerAndMethodSlotsIndependently()
    {
        var owner = HandBuiltModel.Class("Reader<>");
        var element = new TypeParameter("T", 0, new(null), owner);
        var result = new TypeParameter("U", 0, new(null), null);
        owner.TypeParametersList.Add(element);
        var method = new Method("Map", result, [new Parameter("item", element)], default) { DeclaringType = owner };
        method.TypeParametersList.Add(result);
        var source = HandBuiltModel.Struct("Source");
        var target = HandBuiltModel.Struct("Target");

        var signature = new MethodKey(method, new ConstructedType(owner, [source]), [target]).Close();

        Assert.Same(source, Assert.Single(signature.Parameters));
        Assert.Same(target, signature.Result);
    }
}
