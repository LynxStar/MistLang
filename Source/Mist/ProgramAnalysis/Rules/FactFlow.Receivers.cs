using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Facts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

internal sealed partial class FactFlow
{
    private readonly ReadonlyInference readonlyInference = new(flowGraphs);

    public FactState AtCall(FactState state, InvocationExpression call)
    {
        if(call is not
            {
                Method: { Modifiers.IsStatic: false, DeclaringBlock: null } method,
                Receiver: MemberAccessExpression { IsConditional: false, Receiver: var receiver } callee
            }
            || state.Results.GetValueOrDefault(receiver) is not { Constant.IsZero: true, Variables: [var before] } evaluated
            || !evaluated.Multipliers[0].IsOne || !MayBeStruct(receiver.Type)
            || !SlotReads.HasSlots(receiver.Type) || StorageLocations.NotALocation(receiver) is not null)
        {
            return state;
        }

        var current = ReceiverStorage(ref state, receiver, method);
        if(current.Equals(evaluated) || current is not { Constant.IsZero: true, Variables: [var owner] } || !current.Multipliers[0].IsOne)
        {
            return state;
        }

        var earlier = state;
        state = state with { Results = state.Results.SetItem(receiver, current) };
        foreach(var capture in call.Captures.Concat(callee.Captures))
        {
            if(SlotReads.ReceiverRead(capture, receiver) is { } read && SlotReads.Parameter(read) is { } slot
                && !(SlotReads.Argument(read, slot) is { } closing && SlotReads.StandsForOneValue(closing)))
            {
                var held = reading.HoldSlot(ref state, owner, read, slot).Variables[0];
                state = SlotReads.Keep(state with { Bindings = state.Bindings.Set(capture, held) }, capture);
            }
        }

        return SlotReads.Plain(receiver.Type) is TypeParameter parameter && !HasBound(parameter, TypeParameterConstraintKind.Struct, [])
            ? Join(earlier, state, (receiver, before, owner))
            : state;
    }

    private Term ReceiverStorage(ref FactState state, Expression receiver, Method method)
    {
        if(SourcePlace.Of(receiver) is not { Site: MemberAccessExpression field, OnSelf: false, Field: { Modifiers.IsStatic: false } member })
        {
            return reading.Read(ref state, receiver);
        }

        if(member.Modifiers.IsReadonly && !UsesReadonlyReceiver(method))
        {
            // A mutable struct method on readonly storage receives the defensive copy made before the arguments.
            return reading.Evaluated(ref state, receiver);
        }

        // Value fields follow their containing storage. A reference on the path was already evaluated to an object.
        var parent = MayBeStruct(field.Receiver.Type) && StorageLocations.NotALocation(field.Receiver) is null
            ? ReceiverStorage(ref state, field.Receiver, method)
            : state.Results.GetValueOrDefault(field.Receiver);
        return parent is not null ? reading.FieldOf(ref state, field, parent) : reading.Evaluated(ref state, receiver);
    }

    private bool UsesReadonlyReceiver(Method method)
    {
        return method.DeclaringType is StructType owner && (owner.IsReadonly || readonlyInference.IsReadonly(method));
    }

    private static bool MayBeStruct(IMistType type)
    {
        return SlotReads.Plain(type) switch
        {
            TypeParameter parameter => !HasBound(parameter, TypeParameterConstraintKind.Class, []),
            var plain => OwnedTypes.IsValueHolder(plain),
        };
    }

    private static bool HasBound(IMistType type, TypeParameterConstraintKind kind, HashSet<TypeParameter> seen)
    {
        return SlotReads.Plain(type) switch
        {
            ClassType or ConstructedType { Definition: ClassType } => kind == TypeParameterConstraintKind.Class,
            StructType or ConstructedType { Definition: StructType } => kind == TypeParameterConstraintKind.Struct,
            TypeParameter parameter when seen.Add(parameter) => parameter.ConstraintsList.Any(constraint => constraint switch
            {
                KeywordConstraint keyword => keyword.Kind == kind
                    || (kind == TypeParameterConstraintKind.Struct && keyword.Kind == TypeParameterConstraintKind.Stampable),
                TypeConstraint bound => HasBound(bound.ConstraintType, kind, seen),
                _ => false,
            }),
            _ => false,
        };
    }
}