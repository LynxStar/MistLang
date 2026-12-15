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
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void AForwarderCallsTheMappedRefSlotThroughItsClosedReceiver(bool relay, bool covariant)
    {
        var fragment = new DeclarationFragments();
        var integer = fragment.Built.Type("Int32");
        var result = covariant ? fragment.Built.Type("String") : integer;
        var root = NativeSlotFragments.Projected("Root<>");
        _ = DeclarationFragments.Parameter(root, root.Scope, "T");
        var dispatchReceiver = fragment.Built.Interner.GetOrCreateConstructedType(root, [integer]);
        var leaf = NativeSlotFragments.Projected("Leaf", dispatchReceiver);
        var parameter = new Parameter("value", integer, new ParameterModifier(false, true, OwnershipKind.Unrestricted, ByRefDirection.Ref));
        var source = new Method("Compare", result, [parameter], DeclarationFragments.Public with { IsClrProjected = true })
        {
            DeclaringType = leaf,
            SlotKind = NativeSlotKind.Defaulted,
        };
        var contract = fragment.Abstract("IOrder");
        var slot = new Method("Check", result, [parameter], DeclarationFragments.Public) { DeclaringType = contract };
        contract.MethodsList.Add(slot);
        var conformer = fragment.Class("Ints");
        conformer.BaseType = leaf;
        var mapping = new MethodMapping(source, slot, contract) { Dispatch = new MappedMethodDispatch(dispatchReceiver, covariant) };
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
        var resultCast = covariant ? "(string)" : "";
        Assert.EndsWith($" => {resultCast}((Clr.Root<int>)this).Compare(ref value);", writer.ToString().Trim(), StringComparison.Ordinal);
    }
}