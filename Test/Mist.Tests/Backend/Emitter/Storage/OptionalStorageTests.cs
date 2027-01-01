using Mist.Backends.CSharpTranspiler.Emitter.Storage;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend.Emitter.Storage;

[Trait("Tier", "1")]
public sealed class OptionalStorageTests
{
    [Fact]
    public void OnlyOptionalReferencesNeedAnAnnotationOnTheirStorageType()
    {
        var text = new CsNamed("System", "String");
        var reference = OptionalStorage.Choose(HandBuiltModel.Class("Text"), text);
        var number = OptionalStorage.Choose(HandBuiltModel.Struct("Count"), new CsNamed("System", "Int32"));

        Assert.Equal(new CsNullable(text), reference.Signature);
        Assert.Same(number.Type, number.Signature);
    }

    [Fact]
    public void ValueStorageDistinguishesZeroFromAbsence()
    {
        var integer = new CsNamed("System", "Int32");
        var storage = OptionalStorage.Choose(HandBuiltModel.Struct("Int32"), integer);
        var zero = new CsLiteral(0, integer);
        var present = storage.Present(zero);

        Assert.True(storage.Type is CsConstructed { Definition: { Namespace: "System", Name: "Nullable" }, Arguments: [var type] } && type == integer);
        Assert.Equal(new CsDefault(storage.Type), storage.Absent);
        Assert.True(present is CsNew { Arguments: [var value] } creation && creation.Type == storage.Type && value == zero);
        Assert.Equal(new CsMember(present, "HasValue"), storage.HasValue(present));
        Assert.Equal(new CsMember(present, "Value"), storage.Unwrap(present));
    }

    [Fact]
    public void ASourceStructUsesNullableUnlessItsPayloadNeedsWritableStorage()
    {
        var assembly = new MistAssembly("App", MistAssemblyKind.Self);
        var token = HandBuiltModel.Struct("Token");
        token.Assembly = assembly;
        var type = new CsNamed("Probe", "Token");
        var owned = HandBuiltModel.OwnedStruct("Gauge");
        owned.Assembly = assembly;

        Assert.True(OptionalStorage.Choose(token, type).Type is CsConstructed { Definition.Name: "Nullable" });
        _ = Assert.IsType<OptionalStorage.Slot>(OptionalStorage.Choose(token, type, addressable: true));
        _ = Assert.IsType<OptionalStorage.Slot>(OptionalStorage.Choose(owned, new CsNamed("Probe", "Gauge")));
    }

    [Fact]
    public void ReferenceStorageKeepsThePayloadAndTestsForNull()
    {
        var text = new CsNamed("System", "String");
        var storage = OptionalStorage.Choose(HandBuiltModel.Class("String"), text);
        var empty = new CsLiteral("", text);

        Assert.Same(text, storage.Type);
        Assert.Equal(new CsDefault(text), storage.Absent);
        Assert.Same(empty, storage.Present(empty));
        Assert.Equal(new CsNotNull(empty), storage.HasValue(empty));
        Assert.Same(empty, storage.Unwrap(empty));
    }
}