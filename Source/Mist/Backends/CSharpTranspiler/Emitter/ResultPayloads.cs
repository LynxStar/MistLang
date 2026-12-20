using Mist.ProgramModel.Construction.Binding;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static class ResultPayloads
{
    public static string Read(string receiver, ResultTypes result, ResultCase selected)
    {
        return $"(({TypeNameEmitter.Emit(result.PayloadType(selected))})(object){receiver}.Value)";
    }

    public static string Release(string receiver, ResultTypes result)
    {
        return $"(({receiver}).IsSuccess ? DROP : DROP)";
    }
}