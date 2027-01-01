using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Facts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

// One edge of a path through the bindings: the value it reaches is the owner of the next edge.
internal readonly record struct SlotRoute(MemberHolder Holder)
{
    public SlotRoute(Value owner, object member) : this(new MemberHolder(owner, member))
    {
    }

    public Value Owner => Holder.Receiver;
    public bool IsSlot => IsSlotHolder(Holder);
    public bool IsPosition => Holder.Member is Field position && TupleStorage.PositionalFields(Owner.Type).Contains(position);
    public bool IsStable => Stable(Holder.Member);

    public static bool IsSlotHolder(object holder)
    {
        return holder is MemberHolder { Member: TypeParameter or AbstractSlot };
    }

    public static bool Stable(object member)
    {
        return member switch
        {
            Field field => field.Modifiers.IsReadonly,
            Property property => StableMembers.IsStable(new PropertyResult(property, property.DeclaringType!, [])),
            _ => false,
        };
    }

    public static SlotRoute Read(Value owner, MemberAccessExpression read, TypeParameter slot)
    {
        return new SlotRoute(owner, SlotReads.Member(read) ?? slot);
    }

    public static (SlotRoute Route, IMistType Type)? Position(Value owner, IMistType type, int index)
    {
        var fields = TupleStorage.PositionalFields(type);
        return index >= 0 && index < fields.Count ? (new SlotRoute(owner, fields[index]), fields[index].Type) : null;
    }

    public SlotRoute On(Value owner)
    {
        return ReferenceEquals(owner, Owner) ? this : new SlotRoute(Holder with { Receiver = owner });
    }

    public Value? Follow(Bindings bindings)
    {
        return bindings.Get(Holder);
    }

    public Bindings Bind(Bindings bindings, Value value)
    {
        return bindings.Set(Holder, value);
    }

    public Bindings CopyTo(Bindings bindings, SlotRoute target)
    {
        return Follow(bindings) is { } value ? target.Bind(bindings, value) : bindings;
    }

    public FactState Restore(FactState state, Value value)
    {
        var known = state.Details.GetValueOrDefault(value) ?? Knowledge.Unknown;
        return state with
        {
            Bindings = Bind(state.Bindings, value),
            Details = IsSlot ? state.Details.SetItem(value, known with { NeedsSlotFactsOnRead = true }) : state.Details,
        };
    }

    public static IEnumerable<(SlotRoute Route, Value Held)> Observed(Bindings bindings)
    {
        foreach(var holder in bindings.Order.OfType<MemberHolder>())
        {
            yield return (new SlotRoute(holder), bindings.Values[holder]);
        }
    }

    public static Bindings CopySlots(Bindings source, Value from, Bindings target, Value to)
    {
        foreach(var (route, held) in Observed(source))
        {
            if(ReferenceEquals(route.Owner, from) && route.IsSlot)
            {
                target = route.On(to).Bind(target, held);
            }
        }

        return target;
    }

    public static ILookup<Value, SlotRoute> Paths(Bindings bindings)
    {
        var routes = Observed(bindings).ToList();
        var paths = routes.Where(edge => edge.Route.IsSlot || edge.Route.IsPosition).Select(edge => edge.Route).ToHashSet();
        if(paths.Count != 0)
        {
            var parents = routes.Where(edge => edge.Route.IsStable || edge.Route.IsPosition).ToLookup(edge => edge.Held, edge => edge.Route);
            var pending = new Queue<Value>(paths.Select(route => route.Owner));
            while(pending.TryDequeue(out var owner))
            {
                foreach(var parent in parents[owner])
                {
                    if(paths.Add(parent))
                    {
                        pending.Enqueue(parent.Owner);
                    }
                }
            }
        }

        return routes.Select(edge => edge.Route).Where(paths.Contains).ToLookup(route => route.Owner);
    }
}