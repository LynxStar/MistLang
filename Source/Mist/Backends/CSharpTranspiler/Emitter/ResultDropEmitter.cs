using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static class ResultDropEmitter
{
    public static bool Needed(IMistType type)
    {
        return ResultTransfers.Payloads(TypeNameEmitter.Closed(type)).Any(payload => LocalLifetimes.IsTracked(payload) || LocalLifetimes.IsScoped(payload));
    }

    public static string? Release(string receiver, IMistType type)
    {
        type = TypeNameEmitter.Closed(type);
        if(!Needed(type))
        {
            return null;
        }

        return ResultTypes.Of(type) is { } result ? ResultPayloads.Release(receiver, result)
            : ResultTypes.Projection(type) is { } projection ? DropInsertion.DropChain($"({receiver}).Payload", projection.Payload)
            : null;
    }
}