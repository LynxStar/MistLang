using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// A tuple literal that is not taken apart where it is written builds an owned tuple, so each owned value it holds
/// moves into it (ownership-v3 Requirement 4.4). One that holds a value whose discipline a tuple cannot keep is refused
/// and changes nothing (<see cref="TupleDisciplineAnalyzer"/>). A deconstruction declaration gives each target its
/// element as a declaration gives its local a value; one over a tuple not written as a literal consumes it whole.
/// </summary>
internal sealed partial class OwnershipFlow
{
    private bool Builds(TupleLiteralExpression tuple)
    {
        return OwnedSlots.IsOwnedValue(tuple.Type) && !OwnedTypes.UndroppedTuple(tuple.Type) && !Deconstructions.IsSplit(tuple, parents);
    }

    private State Built(State state, TupleLiteralExpression tuple)
    {
        foreach(var element in OwnedElements(tuple))
        {
            state = MovedSources(element).Aggregate(state, (current, source) => Move(current, source, element));
        }

        return state;
    }

    private void JudgeBuilt(State state, TupleLiteralExpression tuple)
    {
        var call = CallScope(state);

        foreach(var element in OwnedElements(tuple))
        {
            foreach(var moved in MovedSources(element).Where(Tracked).ToList())
            {
                if(!RefusedInCall(call, moved, element, Action.Move))
                {
                    JudgeAction(state, moved, element, Action.Move);
                    JudgeShared(state, element, "an owned tuple", owned: true);
                }

                call = Hold(call, moved, element, Action.Move);
            }
        }
    }

    private static IEnumerable<Expression> OwnedElements(TupleLiteralExpression tuple)
    {
        return tuple.Elements.Where(element => OwnedSlots.IsOwnedValue(element.Type));
    }

    private State Introduced(State state, TupleDeconstructionStatement deconstruction, LocalVariable target)
    {
        var index = IndexOf(deconstruction, target);

        if(SplitLiteral(deconstruction) is not { } literal)
        {
            state = Forget(state, target) with { Values = state.Values.Remove(Place.Of(target)) };
            return index == 0 && Consumes(deconstruction) ? MovedSources(deconstruction.Initializer).Aggregate(state, (current, source) => Move(current, source, deconstruction.Initializer)) : state;
        }

        if(index < 0)
        {
            return state;
        }

        var element = literal.Elements[index];
        state = BindValue(state, target, element, deconstruction);

        if(LeaseOf(target) is { } lease)
        {
            return state with { Leases = state.Leases.SetItem(target, LoansOf(state, element, lease)) };
        }

        return target.IsRef ? state : MovedSources(element).Where(source => MovesInto(target, source)).Aggregate(state, (current, source) => Move(current, source, element));
    }

    private void JudgeIntroduced(State state, TupleDeconstructionStatement deconstruction, LocalVariable target)
    {
        var index = IndexOf(deconstruction, target);

        if(SplitLiteral(deconstruction) is not { } literal)
        {
            if(index == 0 && Consumes(deconstruction))
            {
                foreach(var source in MovedSources(deconstruction.Initializer).Where(Tracked))
                {
                    JudgeAction(state, source, deconstruction.Initializer, Action.Move);
                }
            }

            return;
        }

        if(index < 0)
        {
            return;
        }

        var element = literal.Elements[index];

        foreach(var source in MovedSources(element))
        {
            if(LeaseOf(target) is { } lease)
            {
                JudgeAction(state, source, element, Lending(lease));
            }
            else if(target.IsRef)
            {
                JudgeAction(state, source, element, Action.View);
            }
            else if(Tracked(source) && MovesInto(target, source))
            {
                JudgeAction(state, source, element, Action.Move);
                JudgeShared(state, element, $"owned binding '{target.Name}'", Honoured(target) == OwnershipKind.Owned);
            }
        }
    }

    private bool Consumes(TupleDeconstructionStatement deconstruction)
    {
        return !(ValueTargets.Elements(deconstruction.Initializer.Type) is { } elements && elements.Count == deconstruction.Targets.Count
            && HandOuts.RefusesAny(elements.Select((element, i) => (element, deconstruction.Targets[i].Type)), OwnedSlots.Clones, context.Model.TypeInterner));
    }

    private static TupleLiteralExpression? SplitLiteral(TupleDeconstructionStatement deconstruction)
    {
        return OwnershipAnalyzer.Unwrapped(deconstruction.Initializer) is TupleLiteralExpression literal && literal.Elements.Count == deconstruction.Targets.Count
            ? literal : null;
    }

    private static int IndexOf(TupleDeconstructionStatement deconstruction, LocalVariable target)
    {
        for(var i = 0; i < deconstruction.Targets.Count; i++)
        {
            if(ReferenceEquals(deconstruction.Targets[i], target))
            {
                return i;
            }
        }

        return -1;
    }
}