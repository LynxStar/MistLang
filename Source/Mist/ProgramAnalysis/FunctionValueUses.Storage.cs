using System.Collections.Immutable;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Sources = System.Collections.Immutable.ImmutableHashSet<Mist.ProgramAnalysis.FunctionValueUses.Callable>;

namespace Mist.ProgramAnalysis;

internal sealed partial class FunctionValueUses
{
    internal sealed record Projection(int Index, Projection? Next)
    {
        public int Depth { get; } = 1 + (Next?.Depth ?? 0);
    }

    private sealed record ElementSlot(object Receiver, int Index, int Arity);

    private static int? Position(MemberAccessExpression access)
    {
        if(access.Member is not FieldResult field)
        {
            return null;
        }

        var type = TupleOf(access.Receiver);
        var named = type as NamedTupleType;
        return (named?.Underlying ?? type as TupleType)?.DeclaredIndex(field.Field, named?.ElementNames);
    }

    private static ITupleType? TupleOf(Expression receiver)
    {
        return (OptionalUnion.InnerType(receiver.Type) ?? receiver.Type) as ITupleType;
    }

    private static IEnumerable<Callable> Embed(Sources sources, int index)
    {
        foreach(var value in sources)
        {
            // Recursive generic calls can wrap values indefinitely. A widened path matches every projection.
            var path = value.Path is { Depth: >= 12 } or { Index: -1 } ? new Projection(-1, null) : new Projection(index, value.Path);
            yield return value with { Path = path };
        }
    }

    private static Sources Select(Sources sources, int index)
    {
        var result = Sources.Empty;
        foreach(var value in sources)
        {
            if(value is { Path.Index: -1 } or { Expression: null, Path: null })
            {
                result = result.Add(value);
            }
            else if(value.Path?.Index == index)
            {
                result = result.Add(value with { Path = value.Path.Next });
            }
        }

        return result.IsEmpty ? Unknown : result;
    }

    private static ImmutableHashSet<object>? Locations(State state, Expression? target)
    {
        if(target is null)
        {
            return null;
        }

        return Operands.Unwrapped(target) switch
        {
            LocalReferenceExpression local => Targets(state, local.Local),
            MemberAccessExpression access when Position(access) is { } position && Locations(state, access.Receiver) is { } parents
                => parents.Select(parent => (object)new ElementSlot(parent, position, TupleOf(access.Receiver)!.ElementTypes.Count)).ToImmutableHashSet(),
            _ => null,
        };
    }

    private static object RootSlot(object slot)
    {
        return slot is ElementSlot element ? RootSlot(element.Receiver) : slot;
    }

    private static Sources ReadLocation(State state, object slot)
    {
        return slot is ElementSlot element
            ? Select(ReadLocation(state, element.Receiver), element.Index)
            : state.Values.GetValueOrDefault(slot, Unknown);
    }

    private static Sources ReadLocations(State state, ImmutableHashSet<object> slots)
    {
        return slots.SelectMany(slot => ReadLocation(state, slot)).ToImmutableHashSet();
    }

    private static State Store(State state, LocalVariable local, Sources sources)
    {
        return Store(state, Targets(state, local), sources);
    }

    private static State Store(State state, ImmutableHashSet<object> slots, Sources sources)
    {
        foreach(var slot in slots)
        {
            var weak = slots.Count > 1 || (RootSlot(slot) is Storage storage && state.Shared.Contains(storage.Activation));
            var values = weak ? sources.Union(ReadLocation(state, slot)) : sources;
            var location = slot;
            while(location is ElementSlot element)
            {
                location = element.Receiver;
                var siblings = ReadLocation(state, location).SelectMany(value => Siblings(value, element));
                values = siblings.Concat(Embed(values, element.Index)).ToImmutableHashSet();
            }

            state = Remember(state, location, values);
        }

        return state;
    }

    private static IEnumerable<Callable> Siblings(Callable value, ElementSlot element)
    {
        return value switch
        {
            { Path: { } path } => path.Index == element.Index ? [] : [value],
            { Expression: null } => Enumerable.Range(0, element.Arity).Where(index => index != element.Index)
                .Select(index => value with { Path = new Projection(index, null) }),
            _ => [],
        };
    }

    private State Assign(State state, Expression target, Sources sources, bool report)
    {
        if(target is TupleLiteralExpression tuple)
        {
            for(var i = 0; i < tuple.Elements.Count; i++)
            {
                state = Assign(state, tuple.Elements[i], Select(sources, i), report);
            }

            return state;
        }

        if(Locations(state, target) is not { } slots)
        {
            return Escape(sources, state, report);
        }

        if(slots.Select(RootSlot).OfType<LocalVariable>().Any(IsRef))
        {
            state = Escape(sources, state, report);
        }

        return Store(state, slots, sources);
    }

    private State Exchange(State state, Expression exchange, bool report)
    {
        var result = state;
        foreach(var (target, value) in Exchanges.Stores(exchange))
        {
            var sources = exchange is SwapExpression && Locations(state, value) is { } slots
                ? ReadLocations(state, slots) : ValueOf(state, value);
            result = Assign(result, target, sources, report);
        }

        if(exchange is ReplaceExpression replace && Locations(state, replace.Slot) is { } original)
        {
            result = Remember(result, exchange, ReadLocations(state, original));
        }

        return AfterWrite(result, report);
    }
}