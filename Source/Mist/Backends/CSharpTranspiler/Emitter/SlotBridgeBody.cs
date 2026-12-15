using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static class SlotBridgeBody
{
    public static void EmitForwarder(ConcreteType type, Method slot, Method source, string interfaceName, TypeSubstitution substitution,
        HashSet<string> bridged, CSharpWriter writer, DiagnosticBag diagnostics, ref bool anyEmitted)
    {
        var name = $"{interfaceName}.{OverloadNames.Spelled(slot)}";
        var target = OverloadNames.Spelled(source) + MethodEmitter.ForwardingTypeArguments(slot, source);
        var (signature, arguments) = MethodEmitter.Forwarder(slot, source, name, diagnostics, substitution);
        if(bridged.Add(signature))
        {
            TypeEmitter.SeparateMember(writer, ref anyEmitted);
            Emit(type, source, writer, signature, target, arguments, slot.Modifiers.IsRef ? "ref " : "");
        }
    }

    public static void Emit(ConcreteType owner, Method? source, CSharpWriter writer, string signature,
        string member, string arguments, string aliased = "", MappedMethodDispatch? dispatch = null, IMistType? resultType = null)
    {
        var completion = AsyncPromotion.IsPromoted(source) ? ".GetAwaiter().GetResult()" : "";
        if(completion.Length == 0 || source is null || !AsyncStructReceiver.NeedsCell(source))
        {
            var target = dispatch is null ? "this" : $"(({TypeNameEmitter.Emit(dispatch.Receiver)})this)";
            var resultCast = dispatch is { CastResult: true } && resultType is not null ? $"({TypeNameEmitter.Emit(resultType)})" : "";
            writer.WriteLine($"{signature} => {aliased}{resultCast}{target}.{member}({arguments}){completion};");
            return;
        }

        var receiver = RespelledGroups.OpenOwner(owner);
        var type = TypeNameEmitter.Emit(receiver);
        var occupied = signature + type + arguments;
        var cell = AvailableName("__slotCell", occupied);
        var result = AvailableName("__slotResult", occupied);
        var tail = arguments.Length == 0 ? "" : ", " + arguments;
        var call = $"{TypeNameEmitter.Emit(receiver)}.{member}({cell}{tail}){completion}";
        var returnsValue = !OptionalUnion.IsVoid(source.ReturnType);

        writer.WriteLine(signature);
        using(writer.Block())
        {
            writer.WriteLine($"var {cell} = new {AsyncLentLocations.CellType(type)}(this);");
            writer.WriteLine(returnsValue ? $"var {result} = {call};" : $"{call};");
            writer.WriteLine($"this = {cell}.Value;");
            if(returnsValue)
            {
                writer.WriteLine($"return {result};");
            }
        }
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