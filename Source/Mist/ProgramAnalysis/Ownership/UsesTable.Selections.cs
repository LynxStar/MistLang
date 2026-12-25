using System.Collections.Immutable;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.ProgramAnalysis.Ownership;

/// <summary>
/// What <c>a ?? b</c> and a <c>switch</c> stand for: each place their result may be, so whatever takes the result
/// uses every one of them (ownership-v3 Requirement 21.7). An arm answers two takers. To the switch it is
/// <see cref="Chosen"/>, its result with a name the arm's own pattern or guard lent read as the place that name
/// was bound to, through every such name between it and the scrutinee. To the full expression it is
/// <see cref="Surviving"/>: the names of its own that own a value its result is reached through, as temporaries,
/// because the arm's End leaves exactly the places the arm stands as and the full expression ends them. So a result
/// that is a field of such a name keeps the name alive without the field ever being ended on its own. A name lent by
/// a selection that yields no one place stands for each of them and stays their Lease (<see cref="Stands.Leases"/>):
/// none of them is the one a Move would leave Moved.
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

        return new Stands(stands, places, [.. all.SelectMany(operand => operand.First)]) { Leases = [.. all.SelectMany(operand => operand.Leases)] };
    }

    private static ImmutableArray<Call> Arming(SwitchArm node, BodyView view)
    {
        if(view.Taker(node) is not SwitchExpression switched)
        {
            return [];
        }

        var initial = ReferenceEquals(switched.Arms[0], node);
        var first = initial ? Operand(switched.Scrutinee, view).First : [];

        if(node.Pattern is CatchAllPattern { Binding: null })
        {
            return first;
        }

        var tested = Scrutinee(node.Pattern, view);

        var reads = Takes.By(tested.Stands, UseAction.Read, tested.At, view);

        return reads.IsEmpty ? first : [.. first, new Call { Uses = reads, Continues = !initial && tested.Stands.As == StandsAs.Temporary ? switched : null }];
    }

    internal static Expression? SwitchFieldOwner(SwitchExpression choice, BodyView view)
    {
        if(Operand(choice.Scrutinee, view) is not { As: StandsAs.Places, Places: [{ IsField: true, Root: Expression owner }] })
        {
            return null;
        }

        var source = Operands.Unwrapped(choice.Scrutinee);
        while(source is MemberAccessExpression { IsConditional: false, Member: FieldResult { Field.Modifiers.IsStatic: false }, Receiver: var receiver })
        {
            source = Operands.Unwrapped(receiver);
        }

        return ReferenceEquals(source, owner) && Operand(owner, view).As == StandsAs.Temporary ? owner : null;
    }

    private static bool ReadonlySwitchField(SwitchExpression choice, BodyView view)
    {
        return SwitchFieldOwner(choice, view) is { } owner
            && LenderStorage.Of(choice.Scrutinee, (field, _, _) => !field.Modifiers.IsReadonly && field.DeclaringType?.Modifiers.IsReadonly != true, held: owner) is null;
    }

    private static Stands Chosen(SwitchArm arm, BodyView view)
    {
        var result = Operand(arm.Result, view);

        if(result.As != StandsAs.Places)
        {
            return result;
        }

        var bound = result.Places.SelectMany(place => BoundTo(arm, place, view).Select(found => (found.Place, Lease: result.LeaseOf(place) ?? found.Lease))).ToList();
        ImmutableArray<Place> places = [.. bound.Select(found => found.Place).Distinct()];
        var owned = places.All(place => !place.IsField && BinderOf(arm, place) is not null && OwnsItsValue(place, view));

        return new Stands(owned ? StandsAs.Temporary : StandsAs.Places, places, result.First)
        {
            Leases = [.. bound.Where(found => found.Lease is not null).Select(found => (found.Place, found.Lease!.Value))],
        };
    }

    private static IEnumerable<(Place Place, Place? Lease)> BoundTo(SwitchArm arm, Place place, BodyView view)
    {
        if(BinderOf(arm, place) is not { } binder || OwnsItsValue(place, view) || Scrutinee(binder, view) is not { Stands.Places: { IsEmpty: false } lenders } matched)
        {
            return [(place, null)];
        }

        var leased = !place.IsField && !NamesOnePlace(matched.At);

        return lenders.SelectMany(lender => BoundTo(arm, Rerooted(place, new Place(place.Root), lender), view))
            .Select(found => (found.Place, leased || found.Lease is not null ? place : (Place?)null));
    }

    private static bool NamesOnePlace(object scrutinee)
    {
        return scrutinee is not Expression selection || SelectedPlaces.Resolved(selection) switch
        {
            SwitchExpression or CoalesceExpression => false,
            LocalReferenceExpression { Local: var name } => !Within(selection).OfType<Pattern>().Any(pattern => ReferenceEquals(pattern.Binding, name)),
            _ => true,
        };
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