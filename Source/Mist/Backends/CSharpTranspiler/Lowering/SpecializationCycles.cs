namespace Mist.Backends.CSharpTranspiler.Lowering;

internal sealed class SpecializationCycles<TSlot, TUse> where TSlot : notnull where TUse : class
{
    private sealed class Slot
    {
        public readonly List<Edge> Outgoing = [];
    }

    private sealed record Edge(Slot From, Slot To, bool Strict, List<TUse> Uses);

    private readonly Dictionary<TSlot, Slot> slots = [];
    private readonly List<Edge> growing = [];

    private Slot Get(TSlot key)
    {
        if(!slots.TryGetValue(key, out var slot))
        {
            slot = new Slot();
            slots.Add(key, slot);
        }

        return slot;
    }

    private (Edge Edge, bool Added) Connect(Slot from, Slot to, bool strict, TUse use)
    {
        if(from.Outgoing.Find(edge => edge.To == to && edge.Strict == strict) is { } known)
        {
            return (known, false);
        }

        var edge = new Edge(from, to, strict, [use]);
        from.Outgoing.Add(edge);
        if(strict)
        {
            growing.Add(edge);
        }

        return (edge, true);
    }

    public TUse? Add(TSlot from, TSlot to, bool strict, TUse use)
    {
        return !Connect(Get(from), Get(to), strict, use).Added ? null
            : growing.FirstOrDefault(edge => Path(edge.To, edge.From, true) is not null)?.Uses[0];
    }

    public IReadOnlyList<IReadOnlyList<TUse>>? Loop(TSlot from, TSlot to, bool strict, TUse use)
    {
        var source = Get(from);
        var target = Get(to);
        var (edge, added) = Connect(source, target, strict, use);
        if(!added && !edge.Uses.Contains(use, ReferenceEqualityComparer.Instance))
        {
            edge.Uses.Add(use);
        }

        if(growing.Count == 0 || Path(target, source, strict) is not { } path)
        {
            return null;
        }

        path.Add(edge.Uses);
        return path;
    }

    private readonly Queue<(Slot Slot, bool Grows)> pending = new();
    private readonly Dictionary<(Slot Slot, bool Grows), (Edge Edge, bool Before)> previous = [];

    private List<IReadOnlyList<TUse>>? Path(Slot start, Slot end, bool grows)
    {
        pending.Clear();
        previous.Clear();
        pending.Enqueue((start, grows));
        while(pending.TryDequeue(out var position))
        {
            var (slot, strict) = position;
            if(slot == end && strict)
            {
                var path = new List<IReadOnlyList<TUse>>();
                while(position != (start, grows))
                {
                    var (edge, before) = previous[position];
                    path.Add(edge.Uses);
                    position = (edge.From, before);
                }

                path.Reverse();
                return path;
            }

            foreach(var edge in slot.Outgoing)
            {
                var next = (edge.To, strict || edge.Strict);
                if(next != (start, grows) && previous.TryAdd(next, (edge, strict)))
                {
                    pending.Enqueue(next);
                }
            }
        }

        return null;
    }
}