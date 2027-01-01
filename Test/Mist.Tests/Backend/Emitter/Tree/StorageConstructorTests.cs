using Mist.Backends.CSharpTranspiler.Emitter.Storage;
using Mist.Backends.CSharpTranspiler.Emitter.Tree;
using Mist.ProgramModel.Model.Enums;

namespace Mist.Tests.Backend.Emitter.Tree;

[Trait("Tier", "2")]
public sealed class StorageConstructorTests
{
    [Fact]
    public void CopyDelegatesInheritedValuesAndAssignsItsOwnReadonlyBackingField()
    {
        var tag = new CsNamed("System", "ValueTuple");
        var text = new CsNamed("System", "String");
        var parent = new CsNamed("Demo", "Parent");
        var owner = new CsNamed("Demo", "Child");
        var inherited = new StorageConstructor(new CsSignature(parent, parent.Name, null, false, [tag, text]), ["id"], null);
        var shape = new StorageConstructor(new CsSignature(owner, owner.Name, null, false, [tag, text, text]), ["id", "Title"], inherited);
        var field = new CsField(Accessibility.Private, false, true, text, "Title", null)
        {
            Property = new AccessorLayout("Title", Accessibility.Public, null, null, false) { Storage = "__storage_Title" },
        };

        var method = TreeBuilder.StorageMethod(shape, new Dictionary<string, CsField> { [field.Name] = field });

        Assert.Equal(Accessibility.Internal, method.Access);
        var chain = Assert.IsType<CsDelegation>(method.Initializer);
        Assert.Same(inherited.Signature, chain.Target);
        Assert.Equal([new CsDefault(tag), new CsVariable(method.Parameters[1])], chain.Arguments.AsEnumerable());
        var write = Assert.IsType<CsAssign>(Assert.Single(method.Body.Statements));
        Assert.Equal(new CsMember(new CsThis(), "__storage_Title"), write.Target);
        Assert.Equal(new CsVariable(method.Parameters[2]), write.Value);
    }
}