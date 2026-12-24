using System.Collections.Immutable;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Holdings = System.Collections.Immutable.ImmutableDictionary<Mist.ProgramModel.Model.LocalVariable, System.Collections.Immutable.ImmutableHashSet<Mist.ProgramAnalysis.Handling.Held>>;
using Moves = System.Collections.Generic.IReadOnlyDictionary<string, System.Collections.Immutable.ImmutableHashSet<Mist.ProgramAnalysis.Handling.Held>>;

namespace Mist.ProgramAnalysis.Handling;

/// <summary>
/// What each field of the member's own instance holds at each point, where <c>bodyOf</c> says what the instance's own methods
/// leave in it. A method that links two fields matters only to what runs after it and until the field is given something else,
/// so the record that has no order cannot answer a read of a field. A value whose field is not known is left out.
/// </summary>
internal sealed partial class HeldValues
{
    private readonly Func<CalledMember, HeldValues?>? bodyOf;
    private readonly Dictionary<string, FieldSlot> slots = new(StringComparer.Ordinal);

    public bool HasMoves { get; private set; }

    public Moves? Left { get; private set; }

    public IReadOnlyList<Moves> Amid { get; private set; } = [];

    public ImmutableHashSet<Held> LetGo { get; private set; } = Held.Nothing;

    public ImmutableHashSet<Placed> LeftAtExit => [.. (Left ?? ImmutableDictionary<string, ImmutableHashSet<Held>>.Empty).Where(entry => !IsOfFunctions(entry.Key)).SelectMany(entry => entry.Value
        .Where(held => held.Source is not InstancePart && (IsInstanceFollowed || !HandlingPromises.IsPromised(held.Source))).Select(held => new Placed(entry.Key, held)))];

    private static bool IsOwnPlace(object? node)
    {
        return node is FieldReferenceExpression { Field.Modifiers.IsStatic: false }
            or PropertyReferenceExpression { Property: { Modifiers.IsStatic: false, Getter.IsAuto: true } }
            or MemberAccessExpression
        {
            Receiver: ThisExpression,
            Member: FieldResult { Field.Modifiers.IsStatic: false } or PropertyResult { Property: { Modifiers.IsStatic: false, Getter.IsAuto: true } },
        };
    }

    private void Leave(FlowSolution<Holdings> solution)
    {
        Left = bodyOf is null || !solution.ReachesExit ? null : LeftBy(solution.AtExit);
        LetGo = Left is null ? Held.Nothing : HeldBy(solution.AtExit, HandedOver);
    }

    private Dictionary<string, ImmutableHashSet<Held>> LeftBy(Holdings state)
    {
        return state.Keys.OfType<FieldSlot>().Select(slot => slot.Name).Union(sharedPlaces)
            .ToDictionary(place => place, place => HeldBy(state, SlotOf(place)), StringComparer.Ordinal);
    }

    private void Find(Expression place, Holdings state)
    {
        if(bodyOf is not null)
        {
            Read(place, HeldBy(state, SlotOf(PlaceOf(place))));
        }
    }

    private Holdings Fill(Holdings state, Expression target, ImmutableHashSet<Held> held, bool mayKeep)
    {
        return bodyOf is null || !IsOwnPlace(target) ? state
            : (target.Type is IFunctionType ? state.SetItem(SlotOf(FunctionsIn(PlaceOf(target))), Held.Nothing) : state).SetItem(SlotOf(PlaceOf(target)), mayKeep ? held.Union(HeldBy(state, SlotOf(PlaceOf(target)))) : held);
    }

    private Holdings Move(Holdings state, CalledMember called)
    {
        var body = BodyOnInstance(called);

        foreach(var amid in body?.Amid ?? [])
        {
            Meet(Moved(state, amid, called));
        }

        return body?.Left is { } moves ? Moved(state, moves, called) : state;
    }

    private HeldValues? BodyOnInstance(CalledMember called)
    {
        return bodyOf is not null && IsOnOwnInstance(called) && called is { RunsOnInstance: true, DeclaringType: ConcreteType } ? bodyOf(called) : null;
    }

    private Holdings Moved(Holdings state, Moves moves, CalledMember called)
    {
        return moves.Aggregate(state, (current, move) => current.SetItem(SlotOf(move.Key), [.. move.Value.SelectMany(held => Moved(state, called, move.Key, held))]));
    }

    private IEnumerable<Held> Moved(Holdings state, CalledMember called, string place, Held held)
    {
        return held.Source switch
        {
            not InstancePart when IsOfFunctions(place) => MovedFunctions(state, called, held),
            InstancePart { Place: WholeInstance } => [],
            InstancePart part => changeability.Closed(held.OnlyIf, called.Closing)
                .SelectMany(parameter => HeldBy(state, SlotOf(part.Place)).Select(value => value with { OnlyIf = value.OnlyIf ?? parameter })),
            _ when called.Member is null => [held],
            var source => called.LocalFunction is not null || TakesFromCaller(called, source) || IsParameterOf(called, source) ? Mapped(called, source, held.OnlyIf) : [],
        };
    }

    private FieldSlot SlotOf(string place)
    {
        return slots.TryGetValue(place, out var slot) ? slot : slots[place] = new FieldSlot(place);
    }

    private sealed class FieldSlot(string place) : LocalVariable(place, ErrorType.Instance);
}