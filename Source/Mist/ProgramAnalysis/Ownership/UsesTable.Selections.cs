using System.Collections.Immutable;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;

namespace Mist.ProgramAnalysis.Ownership;

/// <summary>
/// What <c>a ?? b</c> and a <c>switch</c> stand for: each place their result may be, so whatever takes the result
/// uses every one of them (ownership-v3 Requirement 21.7). An arm answers two takers. To the switch it is
/// <see cref="Chosen"/>, its result with a name the arm's own pattern or guard lent read as the place that name
/// was bound to, through every such name between it and the scrutinee. To the full expression it is
/// <see cref="Surviving"/>: the names of its own that own a value its result is reached through, as temporaries,
/// because the arm's End leaves exactly the places the arm stands as and the full expression ends them. So a result
/// that is a field of such a name keeps the name alive without the field ever being ended on its own.
/// </summary>
internal static partial class UsesTable
{
    private static Stands Either(IEnumerable<Stands> operands)
    {
        var all = operands.ToList();
        ImmutableArray<Place> places = [.. all.Where(operand => operand.As is StandsAs.Places or StandsAs.Temporary).SelectMany(operand => operand.Places).Distinct()];
        var stands = !places.IsEmpty ? all.Exists(operand => operand.As == StandsAs.Places) ? StandsAs.Places : StandsAs.Temporary
            : all.TrueForAll(operand => operand.As == StandsAs.Nothing) ? StandsAs.Nothing
            : StandsAs.Copy;

        return new Stands(stands, places, [.. all.SelectMany(operand => operand.First)]);
    }

    private static ImmutableArray<Call> Arming(SwitchArm node, BodyView view)
    {
        if(view.Taker(node) is not SwitchExpression switched)
        {
            return [];
        }

        var first = ReferenceEquals(switched.Arms[0], node) ? Operand(switched.Scrutinee, view).First : [];

        if(node.Pattern is CatchAllPattern { Binding: null })
        {
            return first;
        }

        var tested = Scrutinee(node.Pattern, view);

        return [.. first, .. Made(Takes.By(tested.Stands, UseAction.Read, tested.At, view))];
    }

    private static ImmutableArray<Call> CheckingGuardedMoves(FlowStep step, ImmutableArray<Call> calls, BodyView view)
    {
        var moves = ImmutableArray<Use>.Empty;
        foreach(var arm in CheckedArms(step, view))
        {
            if(view.Taker(arm) is SwitchExpression switched && switched.Arms.TakeWhile(earlier => !ReferenceEquals(earlier, arm))
                .FirstOrDefault(earlier => earlier.Guard is not null && MovesWhole(earlier, switched, view)) is { } origin)
            {
                moves = moves.AddRange(Takes.By(Operand(switched.Scrutinee, view), UseAction.Move, origin, view));
            }
        }

        // The written guard rule checks the alternative move even when the graph folds away guard failure; it does not change the state carried out of the arm.
        return moves.IsEmpty ? calls : [.. calls.Select(call => call with { PossibleMoves = moves })];
    }

    private static bool MovesWhole(SwitchArm arm, SwitchExpression switched, BodyView view)
    {
        return Within(arm.Pattern).OfType<Pattern>().Any(pattern => Moves(pattern) && ReferenceEquals(Scrutinee(pattern, view).At, switched.Scrutinee));
    }

    private static IEnumerable<SwitchArm> CheckedArms(FlowStep step, BodyView view)
    {
        if(step is { Kind: FlowStepKind.Run, Node: SwitchArm tested })
        {
            yield return tested;
        }

        for(var child = step.Node; view.Taker(child) is { } parent; child = parent)
        {
            if(parent is SwitchArm arm && (ReferenceEquals(child, arm.Guard) || ReferenceEquals(child, arm.Pattern)))
            {
                yield return arm;
            }
        }
    }

    private static Stands Chosen(SwitchArm arm, BodyView view)
    {
        var result = Operand(arm.Result, view);

        if(result.As != StandsAs.Places)
        {
            return result;
        }

        ImmutableArray<Place> places = [.. result.Places.SelectMany(place => BoundTo(arm, place, view)).Distinct()];
        var owned = places.All(place => !place.IsField && BinderOf(arm, place) is not null && OwnsItsValue(place, view));

        return new Stands(owned ? StandsAs.Temporary : StandsAs.Places, places, result.First);
    }

    private static IEnumerable<Place> BoundTo(SwitchArm arm, Place place, BodyView view)
    {
        var lenders = BinderOf(arm, place) is { } binder && !OwnsItsValue(place, view) ? Scrutinee(binder, view).Stands.Places : [];

        return lenders.IsEmpty ? [place] : lenders.SelectMany(lender => BoundTo(arm, Rerooted(place, new Place(place.Root), lender), view));
    }

    private static Stands Surviving(SwitchArm arm, BodyView view)
    {
        var chosen = Chosen(arm, view);
        ImmutableArray<Place> names =
        [
            .. chosen.Places.Where(place => BinderOf(arm, place) is not null && OwnsItsValue(place, view)).Select(place => new Place(place.Root)).Distinct(),
        ];

        return names.IsEmpty ? chosen : new Stands(StandsAs.Temporary, names, chosen.First);
    }

    private static Pattern? BinderOf(SwitchArm arm, Place place)
    {
        return place.Root is LocalVariable name
            ? Within(arm.Pattern).Concat(arm.Guard is null ? [] : Within(arm.Guard)).OfType<Pattern>().FirstOrDefault(pattern => ReferenceEquals(pattern.Binding, name))
            : null;
    }

    private static bool OwnsItsValue(Place place, BodyView view)
    {
        return Lends(view.HolderOf(new Place(place.Root))) is null;
    }
}