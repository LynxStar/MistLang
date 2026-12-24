using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static class SlotBridgeBody
{
    public static void EmitForwarder(ConcreteType type, Method slot, Method source, string interfaceName, TypeSubstitution substitution,
        HashSet<string> bridged, CSharpWriter writer, DiagnosticBag diagnostics, ref bool anyEmitted, string? unpacked = null, VariadicUseRegistry? uses = null, Func<Parameter, string?>? spell = null)
    {
        foreach(var width in TypeEmitter.RestatedWidths(slot, uses, type))
        {
            using var specialized = width?.Enter();
            EmitAtWidth(type, slot, source, interfaceName, substitution, bridged, writer, diagnostics, ref anyEmitted, unpacked, spell);
        }
    }

    public static List<string> Signatures(ConcreteType type, Method slot, Method source, string interfaceName, TypeSubstitution substitution, VariadicUseRegistry? uses)
    {
        var signatures = new List<string>();

        foreach(var width in TypeEmitter.RestatedWidths(slot, uses, type))
        {
            using var specialized = width?.Enter();
            signatures.Add(MethodEmitter.Forwarder(slot, source, Name(slot, source, interfaceName), new DiagnosticBag(), substitution).Signature);
        }

        return signatures;
    }

    private static string Name(Method slot, Method source, string interfaceName)
    {
        return $"{interfaceName}.{TypeEmitter.AtWidths(slot, TypeEmitter.AtWidths(source, OverloadNames.Spelled(slot)))}";
    }

    private static void EmitAtWidth(ConcreteType type, Method slot, Method source, string interfaceName, TypeSubstitution substitution,
        HashSet<string> bridged, CSharpWriter writer, DiagnosticBag diagnostics, ref bool anyEmitted, string? unpacked, Func<Parameter, string?>? spell)
    {
        var name = Name(slot, source, interfaceName);
        var called = TypeEmitter.AtWidths(slot, source.ImplementedClosing is null
            ? OverloadNames.Spelled(source) : UnionSpecialization.Copied(QualifiedCall.HiddenName(source), UnionSpecialization.CopyOf(source)));
        var target = called + MethodEmitter.ForwardingTypeArguments(slot, source);
        var (signature, arguments) = MethodEmitter.Forwarder(slot, source, name, diagnostics, substitution, unpacked, spell);
        if(bridged.Add(signature))
        {
            TypeEmitter.SeparateMember(writer, ref anyEmitted);
            using var closed = TypeNameEmitter.Substituting(substitution);
            var restated = slot.ParametersList.Exists(parameter => OptionalUnion.InnerType(parameter.Type) is TypeParameter)
                ? MethodEmitter.ConstraintLines(slot, overriding: true) : [];
            Emit(type, source, writer, string.Join(" ", restated.Prepend(signature)), target, arguments, slot);
        }
    }

    public static void EmitMapped(ConcreteType owner, Method? source, Method contract, CSharpWriter writer,
        string signature, string member, string arguments, MappedMethodDispatch? dispatch)
    {
        if(dispatch is null)
        {
            Emit(owner, source, writer, signature, member, arguments, contract);
            return;
        }

        var resultCast = dispatch.CastResult ? $"({TypeNameEmitter.Emit(contract.ReturnType)})" : "";
        var receiver = $"(({TypeNameEmitter.Emit(dispatch.Receiver)})this)";
        if(dispatch is { OpenSlot: { } openSlot, Receiver: ConstructedType closing })
        {
            OpenClrSlotCall.Emit(writer, signature, contract, openSlot, closing, receiver, arguments, resultCast);
            return;
        }

        var completion = AsyncPromotion.IsPromoted(source) ? ".GetAwaiter().GetResult()" : "";
        var invocation = $"{resultCast}{receiver}.{member}({arguments}){completion}";
        writer.WriteLine($"{signature} => {GenericReadonlyLoan.ForwardedResult(contract, source, invocation)};");
    }

    public static void Emit(ConcreteType owner, Method? source, CSharpWriter writer, string signature,
        string member, string arguments, Method? slot = null)
    {
        var completion = AsyncPromotion.IsPromoted(source) ? ".GetAwaiter().GetResult()" : "";
        if(completion.Length == 0 || source is null || !AsyncStructReceiver.AcceptsStorage(source))
        {
            var hidden = MappedDefaultCall.Closing(owner, source) ?? (source?.ImplementedClosing is null ? HiddenBaseCall.ReceiverType(owner, source) : null);
            var receiver = hidden is null ? "this" : $"(({TypeNameEmitter.Emit(hidden)})this)";
            var invocation = $"{receiver}.{member}({arguments}){completion}";
            if(slot is not null && SlotBridgeEmitter.AwaitsAnswer(slot))
            {
                writer.WriteLine(signature);
                using(writer.Block())
                {
                    ReturnWidened(slot, invocation, signature + invocation, writer);
                }

                return;
            }

            var resultExpression = slot is null ? invocation : GenericReadonlyLoan.ForwardedResult(slot, source, invocation);
            writer.WriteLine($"{signature} => {resultExpression};");
            return;
        }

        var opened = RespelledGroups.OpenOwner(owner);
        var type = TypeNameEmitter.Emit(opened);
        var occupied = signature + type + arguments;
        var cell = AvailableName("__slotCell", occupied);
        var result = AvailableName("__slotResult", occupied);
        var tail = arguments.Length == 0 ? "" : ", " + arguments;
        var call = $"{TypeNameEmitter.Emit(opened)}.{member}({BodyEmitter.AsReceiverLoan(cell, opened, AsyncPromotion.Declaration(source))}{tail}){completion}";
        var returnsValue = !OptionalUnion.IsVoid(source.ReturnType);

        writer.WriteLine(signature);
        using(writer.Block())
        {
            writer.WriteLine($"var {cell} = new {AsyncLentLocations.CellType(type)}(this);");
            writer.WriteLine(returnsValue ? $"var {result} = {call};" : $"{call};");
            writer.WriteLine($"this = {cell}.Value;");
            if(returnsValue && slot is not null && SlotBridgeEmitter.AwaitsAnswer(slot))
            {
                ReturnWidened(slot, result, occupied, writer);
            }
            else if(returnsValue)
            {
                writer.WriteLine($"return {result};");
            }
        }
    }

    /// <summary>
    /// Only the local function is async. C# refuses a by-reference or ref struct parameter on an async method, and an async
    /// method of a struct runs on a copy of it.
    /// </summary>
    private static void ReturnWidened(Method slot, string answer, string occupied, CSharpWriter writer)
    {
        var task = AvailableName("__slotTask", occupied);
        var widen = AvailableName("__slotWiden", occupied);
        using var spelled = TypeNameEmitter.Substituting(TypeSubstitution.Empty, abstractSignature: slot.DeclaringType is AbstractType);
        writer.WriteLine($"var {task} = {answer};");
        writer.WriteLine($"return {widen}();");
        writer.WriteLine($"async {MethodEmitter.EmitReturnType(slot)} {widen}() => await {task};");
    }

    private static string AvailableName(string name, string occupied)
    {
        while(occupied.Contains(name, StringComparison.Ordinal))
        {
            name += "_";
        }

        return name;
    }
}