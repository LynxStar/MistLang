using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static class TupleMemberNames
{
    public static string For(MemberAccessExpression access)
    {
        var receiver = access.BoundReceiverType ?? access.Receiver.Type;
        var named = receiver as NamedTupleType;
        var tuple = named?.Underlying ?? receiver as TupleType;
        var spreads = tuple?.ElementTypes.Any(element => element is SpreadType) == true;
        if(tuple is null || !(spreads || DynamicOperands.Is(access.Receiver))
            || access.Member is not FieldResult { Field: var field }
            || tuple.DeclaredIndex(field, named?.ElementNames) is not { } index
            || tuple.ElementTypes[index] is SpreadType)
        {
            return access.MemberName;
        }

        if(!spreads)
        {
            return ValueTupleNesting.Path(index);
        }

        var prefix = new TupleType([.. tuple.ElementTypes.Take(index)]);
        var slots = TypeNameEmitter.TupleSlots(prefix)!;
        return slots.Any(element => element is SpreadType) ? access.MemberName : TupleType.PositionalName(slots.Count + 1);
    }
}