using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class MappedClrDispatchEmissionTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AForwarderCallsTheMappedRefSlotThroughItsClosedReceiver(bool relay)
    {
        var fragment = new DeclarationFragments();
        var integer = fragment.Built.Type("Int32");
        var root = NativeSlotFragments.Projected("Root<>");
        _ = DeclarationFragments.Parameter(root, root.Scope, "T");
        var dispatchReceiver = fragment.Built.Interner.GetOrCreateConstructedType(root, [integer]);
        var leaf = NativeSlotFragments.Projected("Leaf", dispatchReceiver);
        var parameter = new Parameter("value", integer, new ParameterModifier(false, true, OwnershipKind.Unrestricted, ByRefDirection.Ref));
        var source = new Method("Compare", integer, [parameter], DeclarationFragments.Public with { IsClrProjected = true })
        {
            DeclaringType = leaf,
            SlotKind = NativeSlotKind.Defaulted,
        };
        var contract = fragment.Abstract("IOrder");
        var slot = new Method("Check", integer, [parameter], DeclarationFragments.Public) { DeclaringType = contract };
        contract.MethodsList.Add(slot);
        var conformer = fragment.Class("Ints");
        conformer.BaseType = leaf;
        var mapping = new MethodMapping(source, slot, contract) { DispatchReceiver = dispatchReceiver };
        conformer.ConformancesList.Add(new ConformanceDeclaration(conformer, contract, "Probe", [mapping], [], HandBuiltModel.Node()));

        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        var emitted = false;
        if(relay)
        {
            InheritedDefaultBridges.EmitRelays(conformer, writer, diagnostics, ref emitted);
        }
        else
        {
            ConformanceEmitter.Emit(conformer, writer, diagnostics, ref emitted);
        }

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.EndsWith(" => ((Clr.Root<int>)this).Compare(ref value);", writer.ToString().Trim(), StringComparison.Ordinal);
    }
}