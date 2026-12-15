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
    [InlineData(false, false, ByRefDirection.Ref, false, null)]
    [InlineData(true, false, ByRefDirection.Ref, false, null)]
    [InlineData(false, true, ByRefDirection.Ref, false, null)]
    [InlineData(true, true, ByRefDirection.Ref, false, null)]
    [InlineData(false, true, ByRefDirection.None, false, null)]
    [InlineData(true, true, ByRefDirection.None, false, null)]
    [InlineData(false, false, ByRefDirection.Ref, true, "struct")]
    [InlineData(true, false, ByRefDirection.Ref, true, "unmanaged")]
    public void AForwarderUsesTheReceiverAndDeclarationChosenForTheClrSlot(
        bool relay, bool covariant, ByRefDirection direction, bool callOpenSlot, string? constraint)
    {
        var fragment = new DeclarationFragments();
        var integer = fragment.Built.Type("Int32");
        var result = covariant ? fragment.Built.Type("String") : integer;
        var root = NativeSlotFragments.Projected("Root<>");
        var element = DeclarationFragments.Parameter(root, root.Scope, "T");
        if(constraint is not null)
        {
            element.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Struct));
            element.ConstraintsList.Add(new ConstructorConstraint([]));
            element.ClrDeclaresUnmanaged = constraint == "unmanaged";
        }

        var dispatchReceiver = fragment.Built.Interner.GetOrCreateConstructedType(root, [integer]);
        var leaf = NativeSlotFragments.Projected("Leaf", dispatchReceiver);
        var modifier = new ParameterModifier(false, direction == ByRefDirection.Ref, OwnershipKind.Unrestricted, direction);
        var parameter = new Parameter("value", integer, modifier);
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
        var openSlot = callOpenSlot ? new Method("Compare", result, [new Parameter("value", element, modifier)], source.Modifiers)
        {
            DeclaringType = root,
        } : null;
        var mapping = new MethodMapping(source, slot, contract)
        {
            Dispatch = new MappedMethodDispatch(dispatchReceiver, covariant, openSlot),
        };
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
        var output = writer.ToString();
        if(callOpenSlot)
        {
            Assert.Contains("return __slot\u03bbcall<int>(((Clr.Root<int>)this), ref value);", output, StringComparison.Ordinal);
            Assert.Contains("static int __slot\u03bbcall<__slot\u03bbT0>(Clr.Root<__slot\u03bbT0> __slot\u03bbreceiver, ref __slot\u03bbT0 __slot\u03bbarg0)", output,
                StringComparison.Ordinal);
            Assert.Contains($"where __slot\u03bbT0 : {constraint}{Environment.NewLine}", output, StringComparison.Ordinal);
            Assert.Contains("=> __slot\u03bbreceiver.Compare(ref __slot\u03bbarg0);", output, StringComparison.Ordinal);
            return;
        }

        var resultCast = covariant ? "(string)" : "";
        var passing = direction == ByRefDirection.Ref ? "ref " : "";
        Assert.EndsWith($" => {resultCast}((Clr.Root<int>)this).Compare({passing}value);", output.Trim(), StringComparison.Ordinal);
    }
}