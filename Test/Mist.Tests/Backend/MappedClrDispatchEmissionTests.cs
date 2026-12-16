using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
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

        var output = EmitForwarder(conformer, relay);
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

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void AClrForwarderWrapsTheNativeReadonlyReferenceInTheClosedContractLoan(bool relay, bool callOpenSlot)
    {
        var fragment = new DeclarationFragments();
        var integer = fragment.Built.Type("Int32");
        var readonlyRef = new ParameterModifier(true, true, OwnershipKind.Unrestricted, ByRefDirection.In);
        var returnsRef = DeclarationFragments.Public with { IsRef = true, ReturnsReadonlyRef = true };
        var contract = fragment.Abstract("IReader<>");
        var element = DeclarationFragments.Parameter(contract, contract.Scope, "T");
        contract.MethodsList.Add(new Method("Check", element, [new Parameter("value", element, readonlyRef)], returnsRef)
        {
            DeclaringType = contract,
        });
        var closedContract = fragment.Built.Interner.GetOrCreateConstructedType(contract, [integer]);
        var parameter = new Parameter("value", integer, readonlyRef);
        var slot = new Method("Check", integer, [parameter], returnsRef) { DeclaringType = contract };

        var root = NativeSlotFragments.Projected("Root<>");
        var nativeElement = DeclarationFragments.Parameter(root, root.Scope, "T");
        var receiver = fragment.Built.Interner.GetOrCreateConstructedType(root, [integer]);
        var native = returnsRef with { IsClrProjected = true };
        var source = new Method("Read", integer, [parameter], native) { DeclaringType = root };
        var openSlot = callOpenSlot ? new Method("Read", nativeElement, [new Parameter("value", nativeElement, readonlyRef)], native)
        {
            DeclaringType = root,
        } : null;
        var conformer = fragment.Class("Ints");
        conformer.BaseType = receiver;
        var mapping = new MethodMapping(source, slot, closedContract)
        {
            Dispatch = new MappedMethodDispatch(receiver, false, openSlot),
        };
        conformer.ConformancesList.Add(new ConformanceDeclaration(conformer, closedContract, "Probe", [mapping], [], HandBuiltModel.Node()));

        var output = EmitForwarder(conformer, relay);

        Assert.Contains(
            callOpenSlot
                ? "return new MistGenericReadonlyLoan<int>(in __slot\u03bbcall<int>(((Clr.Root<int>)this), in value.ReadonlyNative));"
                : "=> new MistGenericReadonlyLoan<int>(in ((Clr.Root<int>)this).Read(in value.ReadonlyNative));",
            output);
        if(callOpenSlot)
        {
            Assert.Contains("static ref readonly __slot\u03bbT0 __slot\u03bbcall", output);
            Assert.Contains("=> ref __slot\u03bbreceiver.Read(in __slot\u03bbarg0);", output);
        }
    }

    private static string EmitForwarder(ClassType conformer, bool relay)
    {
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
        return writer.ToString();
    }
}