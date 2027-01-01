using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.Backends.CSharpTranspiler.Emitter.Storage;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend.Emitter.Storage;

[Trait("Tier", "1")]
public sealed class SignatureModifierTests
{
    [Fact]
    public void AStackOnlyStructCanAlsoBeReadonly()
    {
        var type = HandBuiltModel.Struct("Reader");
        type.Modifiers = new MemberModifiers { IsReadonly = true, IsRef = true };

        Assert.True(TypeLayout.ReadonlyType(type));
    }

    [Fact]
    public void OnlyAnInstanceOnMutableStructStorageNeedsTheReadonlyPromise()
    {
        var owner = HandBuiltModel.Struct("Meter");
        var method = new Method("Read", owner, [], default) { DeclaringType = owner };
        var key = new MethodKey(method, owner, []);

        Assert.True(SignatureModifiers.ReadonlyReceiver(key, _ => true));
        Assert.False(SignatureModifiers.ReadonlyReceiver(key, _ => false));
        Assert.False(SignatureModifiers.ReadonlyReceiver(key with { Owner = HandBuiltModel.Class("Box") }, _ => true));
    }

    [Fact]
    public void AFlattenedCollectionMustStillBeTheLastPhysicalParameter()
    {
        var element = HandBuiltModel.Struct("Entry");
        var array = new ConstructedType(new HandBuiltModel().Type("Array<,>"), [element, new UnknownValueType(element)]);
        var method = new Method("All", element, [new Parameter("entries", array) { IsFlattened = true }], default);
        var key = new MethodKey(method, element, []);
        var signature = new ClosedSignature(key, TypeSubstitution.Empty, element, [array], null);

        Assert.True(SignatureModifiers.Collection(signature));
        Assert.False(SignatureModifiers.Collection(signature with { Parameters = [array, element] }));
    }
}