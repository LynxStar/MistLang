using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramModel.Contracts.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// Where C# has no conversion from a delegate a caller spells <c>dynamic</c> to the one a generic emitted once declares. A
/// delegate that takes <c>dynamic</c> can be handed a class of the closing, but one that answers <c>dynamic</c> answers no
/// closing. A null declared type is a slot the generic's own parameter fills whole.
/// </summary>
internal static class NominalDelegates
{
    public static bool Lacks(IMistType? declared, IMistType closed, IMistType given, bool? answers = true)
    {
        if(declared is not null && !DynamicOperands.NamesOwner(declared))
        {
            return false;
        }

        var written = declared is null ? null : UnionSpecialization.Present(declared);
        var (taken, held) = (UnionSpecialization.Present(closed), UnionSpecialization.Present(given));
        return (taken, held) switch
        {
            (IFunctionType to, IFunctionType from) => Lacks((written as IFunctionType)?.ReturnType, to.ReturnType, from.ReturnType, answers)
                || AnyLacks((written as IFunctionType)?.ParameterTypes, to.ParameterTypes, from.ParameterTypes, !answers),
            (ITupleType to, ITupleType from) => AnyLacks((written as ITupleType)?.ElementTypes, to.ElementTypes, from.ElementTypes, answers: null),
            _ => (answers != false || TypeNameEmitter.IsValueKind(taken)) && DynamicOperands.Respells(held) && (written is null ? DynamicOperands.Respells(taken) : DynamicOperands.Respells(written, taken)),
        };
    }

    private static bool AnyLacks(IReadOnlyList<IMistType>? declared, IReadOnlyList<IMistType> closed, IReadOnlyList<IMistType> given, bool? answers)
    {
        return closed.Zip(given).Index().Any(each => Lacks(declared?.Count == closed.Count ? declared[each.Index] : null, each.Item.First, each.Item.Second, answers));
    }
}