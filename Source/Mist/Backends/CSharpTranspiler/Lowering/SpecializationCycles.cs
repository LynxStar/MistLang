namespace Mist.Backends.CSharpTranspiler.Lowering;

internal sealed class SpecializationCycles<TSlot, TUse> where TSlot : notnull where TUse : class
{
    private sealed class Slot
    {
        public readonly List<Edge> Outgoing = [];
    }

    private sealed record Edge(Slot From, Slot To, bool Strict, TUse Use);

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

    private Edge? Connect(Slot from, Slot to, bool strict, TUse use)
    {
        if(from.Outgoing.Exists(edge => edge.To == to && edge.Strict == strict))
        {
            return null;
        }

        var edge = new Edge(from, to, strict, use);
        from.Outgoing.Add(edge);
        if(strict)
        {
            growing.Add(edge);
        }

        return edge;
    }

    public TUse? Add(TSlot from, TSlot to, bool strict, TUse use)
    {
        return Connect(Get(from), Get(to), strict, use) is null ? null
            : growing.FirstOrDefault(edge => Path(edge.To, edge.From, true) is not null)?.Use;
    }

    public IReadOnlyList<TUse>? Loop(TSlot from, TSlot to, bool strict, TUse use)
    {
        var source = Get(from);
        var target = Get(to);
        _ = Connect(source, target, strict, use);
        if(growing.Count == 0 || Path(target, source, strict) is not { } path)
        {
            return null;
        }

        path.Add(use);
        return path;
    }

    private readonly Queue<(Slot Slot, bool Grows)> pending = new();
    private readonly Dictionary<(Slot Slot, bool Grows), (Edge Edge, bool Before)> previous = [];

    private List<TUse>? Path(Slot start, Slot end, bool grows)
    {
        pending.Clear();
        previous.Clear();
        pending.Enqueue((start, grows));
        while(pending.TryDequeue(out var position))
        {
            var (slot, strict) = position;
            if(slot == end && strict)
            {
                var path = new List<TUse>();
                while(position != (start, grows))
                {
                    var (edge, before) = previous[position];
                    path.Add(edge.Use);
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