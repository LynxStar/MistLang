using System.Collections.Immutable;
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
    private static Stands Either(IEnumerable<Stands> operands, bool keepCopyPlaces = false)
    {
        var all = operands.ToList();
        ImmutableArray<Place> places = [.. all.Where(operand => operand.As is StandsAs.Places or StandsAs.Temporary).SelectMany(operand => operand.Places).Distinct()];
        var stands = !places.IsEmpty ? all.Exists(operand => operand.As == StandsAs.Places) ? StandsAs.Places : StandsAs.Temporary
            : all.TrueForAll(operand => operand.As == StandsAs.Nothing) ? StandsAs.Nothing
            : StandsAs.Copy;

        if(stands == StandsAs.Copy && keepCopyPlaces)
        {
            places = [.. all.SelectMany(operand => operand.Places).Distinct()];
        }

        return new Stands(stands, places, [.. all.SelectMany(operand => operand.First)])
        {
            ReadPlaces = [.. all.SelectMany(operand => operand.ReadPlaces).Distinct()],
            Alternatives = all.Exists(operand => !operand.Elements.IsDefault || !operand.Alternatives.IsDefault) ? [.. all] : default,
        };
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

    private static Stands Chosen(SwitchArm arm, BodyView view)
    {
        return ArmResult(Operand(arm.Result, view), arm, view);
    }

    private static Stands ArmResult(Stands result, SwitchArm arm, BodyView view, bool read = false)
    {
        if(result.As != StandsAs.Places && result.Elements.IsDefault && result.Alternatives.IsDefault)
        {
            return read ? result with { ReadPlaces = result.Places } : result;
        }

        var bindings = result.Places.Select(place => BoundTo(arm, place, view, read || result.ReadPlaces.Contains(place))).ToList();
        var bound = bindings.Count == 1 ? bindings[0] : Either(bindings, keepCopyPlaces: true);
        var owned = bound.ReadPlaces.IsEmpty && bound.Places.All(place => !place.IsField && BinderOf(arm, place) is not null && OwnsItsValue(place, view));

        return result with
        {
            As = result.As == StandsAs.Places && owned ? StandsAs.Temporary : result.As,
            Places = bound.Places,
            ReadPlaces = bound.ReadPlaces,
            Elements = result.Elements.IsDefault ? bound.Elements : [.. result.Elements.Select(element => ArmResult(element, arm, view, read))],
            Alternatives = result.Alternatives.IsDefault ? bound.Alternatives : [.. result.Alternatives.Select(operand => ArmResult(operand, arm, view, read))],
        };
    }

    private static Stands BoundTo(SwitchArm arm, Place place, BodyView view, bool read)
    {
        if(BinderOf(arm, place) is { } binder && !OwnsItsValue(place, view) && Scrutinee(binder, view).Stands is { Places.IsEmpty: false } lender)
        {
            return ArmResult(Follow(lender, place.Path.AsSpan()), arm, view, read);
        }

        return Stands.Of(place) with { ReadPlaces = read ? [place] : [] };
    }

    private static Stands Follow(Stands source, ReadOnlySpan<object> path)
    {
        if(path.IsEmpty)
        {
            return source;
        }

        if(!source.Alternatives.IsDefault)
        {
            var projected = new List<Stands>();

            foreach(var operand in source.Alternatives)
            {
                projected.Add(Follow(operand, path));
            }

            return Either(projected, keepCopyPlaces: true);
        }

        if(!source.Elements.IsDefault && path[0] is int position && position < source.Elements.Length)
        {
            return Follow(source.Elements[position], path[1..]);
        }

        var suffix = path.ToArray();
        return source with
        {
            Places = [.. source.Places.Select(place => new Place(place.Root, [.. place.Path, .. suffix]))],
            ReadPlaces = [.. source.ReadPlaces.Select(place => new Place(place.Root, [.. place.Path, .. suffix]))],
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