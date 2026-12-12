using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static class SlotBridgeBody
{
    public static void Emit(ConcreteType owner, Method? source, CSharpWriter writer, string signature,
        string member, string arguments, string aliased = "")
    {
        var completion = AsyncPromotion.IsPromoted(source) ? ".GetAwaiter().GetResult()" : "";
        if(completion.Length == 0 || source is null || !AsyncStructReceiver.NeedsCell(source))
        {
            writer.WriteLine($"{signature} => {aliased}this.{member}({arguments}){completion};");
            return;
        }

        var receiver = RespelledGroups.OpenOwner(owner);
        var type = TypeNameEmitter.Emit(receiver);
        var occupied = signature + type + arguments;
        var cell = AvailableName("__slotCell", occupied);
        var result = AvailableName("__slotResult", occupied);
        var tail = arguments.Length == 0 ? "" : ", " + arguments;
        var call = $"{TypeNameEmitter.StaticOwner(receiver)}.{member}({cell}{tail}){completion}";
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