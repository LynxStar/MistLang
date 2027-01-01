using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.Backends.CSharpTranspiler.Emitter.Declarations;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using static Mist.Tests.Helpers.HandBuiltModel;

namespace Mist.Tests.Backend.Emitter.Declarations;

[Trait("Tier", "2")]
public sealed class IntrinsicBaseTests
{
    [Fact]
    public void AUseBeforeDiscoveryClosesTheResultAgainstTheDeclaringAncestor()
    {
        var root = Struct("Container<>");
        var parameter = new TypeParameter("Element", 0, new(null), root);
        root.TypeParametersList.Add(parameter);
        var element = Struct("Item");
        var child = Struct("Child");
        child.BaseType = new ConstructedType(root, [element]);
        var read = new Method("Read", parameter, [], default) { DeclaringType = root };

        var signature = new MethodKey(read, child, []).Close();

        Assert.Same(element, signature.Result);
        Assert.Same(child, signature.Key.Owner);
    }

    [Fact]
    public void DescendantsShareOneClosedBaseFieldAndReachBothKindsOfInstanceMember()
    {
        var root = Struct("Counter");
        var child = Struct("Child");
        var leaf = Struct("Leaf");
        root.Assembly = new MistAssembly("Standard", MistAssemblyKind.Standard);
        child.Assembly = leaf.Assembly = new MistAssembly("Project", MistAssemblyKind.Self);
        child.BaseType = root;
        leaf.BaseType = child;
        root.Modifiers = new MemberModifiers { IsIntrinsic = true };
        var supplied = new Method("Current", root, [], root.Modifiers) { DeclaringType = root };
        var written = new Method("Read", root, [], default) { DeclaringType = root, Body = Block() };
        root.MethodsList.AddRange([supplied, written]);
        var extra = new Field("Extra", root, default, default) { DeclaringType = child };
        child.FieldsList.Add(extra);
        var closure = new CloseDeclarations(signature => new LoweredBody(signature, [], null,
            new LoweredBlock(signature), new BodyReferences([], [], [])));

        var program = closure.From(null, [leaf, child]);

        Assert.DoesNotContain(program.Declarations, item => item.Type == root);
        var parent = program.Declarations.Single(item => item.Type == child);
        var closed = program.Declarations.Single(item => item.Type == leaf);
        var whole = Assert.IsType<Field>(parent.Table.Base!.WholeValue);
        Assert.Same(root, whole.Type);
        Assert.Equal([whole, extra], closed.Fields.Select(item => item.Declaration));
        Assert.Equal(2, closed.Members.Length);
        foreach(var member in closed.Members)
        {
            Assert.False(member.Signature.Supplied);
            Assert.Same(leaf, member.Signature.Key.Owner);
            Assert.Same(whole, member.Signature.ForwardTo?.Receiver);
            Assert.Equal(MethodKey.Plain(member.Signature.Key.Declaration), member.Signature.ForwardTo?.Target);
        }
    }
}