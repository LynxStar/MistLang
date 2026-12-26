using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static class TupleMemberNames
{
    public static string For(MemberAccessExpression access)
    {
        if(access.Member is FieldResult { TuplePosition: { } counted })
        {
            return TupleType.PositionalName(counted.Index + 1);
        }

        var receiver = access.BoundReceiverType ?? access.Receiver.Type;
        if(Shared(receiver, access.Member) is { } shared)
        {
            return shared;
        }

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

        return ClosedIndex(tuple, index) is { } position ? TupleType.PositionalName(position + 1) : access.MemberName;
    }

    public static int? ClosedIndex(TupleType tuple, int index)
    {
        var prefix = new TupleType([.. tuple.ElementTypes.Take(index)]);
        var slots = TypeNameEmitter.TupleSlots(prefix)!;
        return slots.Any(element => element is SpreadType) ? null : slots.Count;
    }

    public static string? Shared(IMistType receiver, LookupResult? member)
    {
        if(!UnionSpecialization.SharesTupleSpellings() || member is not FieldResult { Field: var field })
        {
            return null;
        }

        var held = BodyEmitter.Unaliased(TypeNameEmitter.Closed(receiver));
        held = OptionalUnion.InnerType(held) is { } present ? BodyEmitter.Unaliased(present) : held;
        var tuple = (held as NamedTupleType)?.Underlying ?? held as TupleType;
        return tuple is not null && !tuple.ElementTypes.Any(element => element is SpreadType)
            && tuple.DeclaredIndex(field, (held as NamedTupleType)?.ElementNames) is { } index
                ? TupleType.PositionalName(index + 1) : null;
    }
}