using System.Collections.Immutable;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Handling;

internal sealed partial class HeldValues
{
    private readonly Func<CalledMember, HandlingEffects?>? effectsOf;

    public bool HasMoves { get; private set; }

    public HandlingEffects? Effects { get; }

    public IEnumerable<Placed> LeftAtExit => Effects?.Exit?.Moves.Replacements.Where(entry => !entry.Key.IsSure)
        .SelectMany(entry => entry.Value.Where(held => held.Source is not InstancePart && (IsInstanceFollowed || !HandlingPromises.IsPromised(held.Source)))
            .Select(held => new Placed(entry.Key.Place, held))) ?? [];

    private HandlingEffects OrderedEffects(EffectSnapshot? exit, ImmutableArray<FieldChanges> amid)
    {
        var parameters = ranIn.SelectMany(entry => entry.Value.Select(ran => new ParameterRun(entry.Key, [.. ran.Run.Offered()], Snapshot(ran.State))));
        var storedRuns = ranKept.Select(ran => new StoredRun(ran.Place, [.. ran.Contexts], Snapshot(isCut || ranKept.Count == RunsFollowed ? MadeUnsure(ran.State) : ran.State)));

        return new HandlingEffects([.. parameters], [.. storedRuns], amid, exit, MayFinishLater, Nodes.Any(ReplacesInstance));
    }

    private EffectSnapshot Snapshot(Holdings state)
    {
        var handed = HeldBy(state, HandedOver);
        return new EffectSnapshot(LeftBy(state), handed.Any(value => !ReferenceEquals(value.Source, OthersRan)), handed.Contains(new Held(OthersRan)));
    }

    private static bool IsOwnPlace(object? node)
    {
        return SourcePlace.Of(node).OwnMember is Field { Modifiers.IsStatic: false }
            or Property { Modifiers.IsStatic: false, Getter.IsAuto: true };
    }

    private FieldChanges LeftBy(Holdings state, bool includeShared = true, bool local = false)
    {
        var sharedFields = includeShared ? sharedPlaces.SelectMany(place => new[] { new InstancePart(place), SureIn(place) }) : [];
        var fields = state.Slots.Keys.OfType<InstancePart>().Union(sharedFields);

        return new FieldChanges(fields.ToImmutableDictionary(slot => slot, sources), state.IsUnsure);

        ImmutableHashSet<Held> sources(InstancePart slot)
        {
            var held = HeldBy(state, slot);
            return local || !slot.IsSure ? held : [.. held.Where(value => value.Source is not Expression)];
        }
    }

    private void Find(Evaluation scope, Expression place, Holdings state)
    {
        if(IsOrdered)
        {
            Read(scope, place, scope.IsSure ? ValuesOf(state, HeldBy(state, SureIn(PlaceOf(place))), place.Type) : HeldBy(state, new InstancePart(PlaceOf(place))));
        }
    }

    private Holdings Fill(Holdings state, Expression target, ImmutableHashSet<Held> held, bool mayKeep)
    {
        if(!IsOrdered || !IsOwnPlace(target))
        {
            return state;
        }

        var slot = new InstancePart(PlaceOf(target));
        return state.SetItem(slot, mayKeep ? held.Union(HeldBy(state, slot)) : held);
    }

    private Holdings Move(Evaluation scope, Holdings state, CalledMember called)
    {
        var effects = EffectsOnInstance(called);

        foreach(var amid in effects?.Amid ?? [])
        {
            Meet(scope, Moved(scope, state, amid, called));
        }

        return effects?.Exit?.Moves is { } moves ? Moved(scope, state, moves, called) : state;
    }

    private HandlingEffects? EffectsOnInstance(CalledMember called)
    {
        return OnInstance(called) ? effectsOf?.Invoke(called) : null;
    }

    private static bool OnInstance(CalledMember called)
    {
        return IsOnOwnInstance(called) && called is { RunsOnInstance: true, DeclaringType: ConcreteType };
    }

    private Holdings Moved(Evaluation scope, Holdings state, FieldChanges moves, CalledMember called)
    {
        return moves.Replacements.Aggregate(moves.IsUnsure ? MadeUnsure(state) : state, (current, move) => current.SetItem(move.Key, [.. move.Value.SelectMany(held => Moved(scope, state, called, move.Key, held))]));
    }

    private IEnumerable<Held> Moved(Evaluation scope, Holdings state, CalledMember called, InstancePart place, Held held)
    {
        return held.Source switch
        {
            not InstancePart when place.IsSure => called.Member is null ? [held] : Handed(called, state, held.Source),
            InstancePart { Place: WholeInstance } => [],
            InstancePart part => changeability.Closed(held.OnlyIf, called.Closing)
                .SelectMany(parameter => HeldBy(state, part).Select(value => value with { OnlyIf = value.OnlyIf ?? parameter })),
            _ when called.Member is null => [held],
            var source => called.LocalFunction is not null || TakesFromCaller(called, source) || IsParameterOf(called, source) ? Mapped(scope, called, source, held.OnlyIf) : [],
        };
    }
}