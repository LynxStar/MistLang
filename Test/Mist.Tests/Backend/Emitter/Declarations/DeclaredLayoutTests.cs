using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.Backends.CSharpTranspiler.Emitter.Storage;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using static Mist.Tests.Helpers.HandBuiltModel;

namespace Mist.Tests.Backend.Emitter.Declarations;

[Trait("Tier", "1")]
public sealed class DeclaredLayoutTests
{
    [Fact]
    public void AClassKeepsInheritedFieldsAndMethodsOnlyOnItsBase()
    {
        var root = Class("Root");
        var child = Class("Child", root);
        var field = new Field("Value", root, default, default);
        var read = new Method("Read", root, [], default) { DeclaringType = root };
        var parent = new MemberTable(root, null, [new(field, root, null)], [MethodKey.Plain(read)], [], []);

        var table = MemberTable.Create(child, child, parent, []);

        Assert.Same(parent, table.Base);
        Assert.Empty(table.Fields);
        Assert.Empty(table.Methods);
    }

    [Fact]
    public void ClosedDefaultsWithTheSameBodyKeepSeparateKeysAndSignatures()
    {
        var owner = Class("Both");
        var contract = new AbstractType("Maker<>", "Probe", null, null, null);
        var parameter = new TypeParameter("T", 0, new(null), contract);
        contract.TypeParametersList.Add(parameter);
        var left = Class("Left");
        var right = Class("Right");
        var slot = new Method("Make", parameter, [], default) { DeclaringType = contract };
        var first = new MethodKey(slot, owner, []) { Contract = new ConstructedType(contract, [left]) };
        var other = first with { Contract = new ConstructedType(contract, [right]) };

        Assert.NotEqual(first, other);
        Assert.Equal(first, first with { Contract = new ConstructedType(contract, [left]) });
        Assert.Same(left, first.Close().Result);
        Assert.Same(right, other.Close().Result);
    }

    [Fact]
    public void ExtensionBlockAndMethodParametersCloseIndependently()
    {
        var block = new ExtensionBlock("item", "Probe", new(null), null) { Assembly = new MistAssembly("Probe", MistAssemblyKind.Self) };
        var receiver = new TypeParameter("T", 0, new(null), null);
        block.TypeParametersList.Add(receiver);
        block.Receiver = new LocalVariable("item", receiver) { IsReceiver = true };
        var argument = new TypeParameter("U", 0, new(null), null);
        var method = new Method("Read", receiver, [new Parameter("other", argument)], default) { DeclaringBlock = block };
        method.TypeParametersList.Add(argument);
        var first = Class("First");
        var second = Class("Second");
        var carrier = new ExtensionCarriers().Close(block, TypeSubstitution.ForParameters([receiver], [first]));

        var signature = new MethodKey(method, carrier, [second]).Close();

        Assert.Same(first, signature.Result);
        Assert.Equal([first, second], signature.Parameters.AsEnumerable());
    }

    [Fact]
    public void GenericForwardersFollowTheReachedSlotsEvenWhenSignaturesArriveInReverse()
    {
        var owner = Class("Reader");
        var contract = new AbstractType("Source", "Probe", null, null, null);
        var method = new Method("Read", owner, [], default) { DeclaringType = contract };
        method.TypeParametersList.Add(new TypeParameter("T", 0, new(null), null));
        var slot = MethodKey.Plain(method);
        var target = MethodKey.Plain(new Method("Read", owner, [], default) { DeclaringType = owner });
        var table = new MemberTable(owner, null, [], [], [], [new SlotBinding(slot, target)]);
        var closed = new ClosedType(owner, owner, table, [], []);
        var first = slot with { Arguments = [Class("Left")] };
        var second = slot with { Arguments = [Class("Right")] };
        var type = new CsNamed("Probe", "Reader");
        var signatures = new Dictionary<MethodKey, CsSignature>
        {
            [second] = new(type, "Second", type, false, []),
            [first] = new(type, "First", type, false, []),
            [target with { Arguments = second.Arguments }] = new(type, "Right", type, false, []),
            [target with { Arguments = first.Arguments }] = new(type, "Left", type, false, []),
        };

        var layout = TypeLayout.Choose(closed, _ => type, signatures, new[] { first, second }.ToLookup(key => key.Owner));

        Assert.Equal([("First", "Left"), ("Second", "Right")], layout.Forwarders.Select(item => (item.Slot.Name, item.Target.Name)));
    }

    [Fact]
    public void ARefStructKeepsStackStorageAndItsDeclarationModifier()
    {
        var stack = Struct("Stack");
        stack.Modifiers = new MemberModifiers { IsRef = true };
        var table = new MemberTable(stack, null, [], [], [], []);
        var closed = new ClosedType(stack, stack, table, [], []);

        var layout = TypeLayout.Choose(closed, _ => throw new InvalidOperationException(),
            new Dictionary<MethodKey, CsSignature>(), Array.Empty<MethodKey>().ToLookup(key => key.Owner));

        Assert.Equal(CsKind.RefStruct, layout.Kind);
        Assert.Equal(Held.OnStackOnly, Representation.Holds(stack));
    }
}