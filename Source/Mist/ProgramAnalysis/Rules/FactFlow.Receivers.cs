using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

internal sealed partial class FactFlow
{
    public FactState AtCall(FactState state, InvocationExpression call)
    {
        if(call is not
            {
                Method: { Modifiers.IsStatic: false, DeclaringBlock: null },
                Receiver: MemberAccessExpression { IsConditional: false, Receiver: var receiver } callee
            }
            || !state.Results.TryGetValue(receiver, out var evaluated) || !MayBeStruct(receiver.Type)
            || !SlotReads.HasSlots(receiver.Type) || StorageLocations.NotALocation(receiver) is not null)
        {
            return state;
        }

        // A struct receiver can name storage whose value changes during argument evaluation.
        var current = reading.Read(ref state, receiver);
        if(current.Equals(evaluated))
        {
            return state;
        }

        state = state with { Results = state.Results.SetItem(receiver, current) };
        foreach(var capture in call.Captures.Concat(callee.Captures))
        {
            if(SlotReads.IsReceiverRead(capture, receiver))
            {
                state = SlotReads.Keep(Give(state, capture, capture.Initializer), capture);
            }
        }

        return state;
    }

    private static bool MayBeStruct(IMistType type)
    {
        return SlotReads.Plain(type) switch
        {
            TypeParameter parameter => !HasClassBound(parameter, []),
            var plain => OwnedTypes.IsValue(plain),
        };
    }

    private static bool HasClassBound(IMistType type, HashSet<TypeParameter> seen)
    {
        return SlotReads.Plain(type) switch
        {
            ClassType or ConstructedType { Definition: ClassType } => true,
            TypeParameter parameter when seen.Add(parameter) => parameter.ConstraintsList.Any(constraint => constraint switch
            {
                KeywordConstraint { Kind: TypeParameterConstraintKind.Class } => true,
                TypeConstraint bound => HasClassBound(bound.ConstraintType, seen),
                _ => false,
            }),
            _ => false,
        };
    }
}