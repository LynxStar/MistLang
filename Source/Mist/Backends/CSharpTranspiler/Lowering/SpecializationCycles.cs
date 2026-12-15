namespace Mist.Backends.CSharpTranspiler.Lowering;

internal sealed class SpecializationCycles<TSlot, TUse> where TSlot : notnull where TUse : class
{
    private readonly Dictionary<TSlot, List<TSlot>> outgoing = [];
    private readonly HashSet<(TSlot From, TSlot To, bool Strict)> seen = [];
    private readonly List<(TSlot From, TSlot To, TUse Use)> growing = [];

    public TUse? Add(TSlot from, TSlot to, bool strict, TUse use)
    {
        if(!seen.Add((from, to, strict)))
        {
            return null;
        }

        if(!outgoing.TryGetValue(from, out var targets))
        {
            targets = [];
            outgoing[from] = targets;
        }

        targets.Add(to);
        if(strict)
        {
            growing.Add((from, to, use));
        }

        return growing.FirstOrDefault(edge => ReturnsToSource(edge.From, edge.To)).Use;
    }

    private bool ReturnsToSource(TSlot source, TSlot target)
    {
        var pending = new Stack<TSlot>();
        var visited = new HashSet<TSlot>();
        pending.Push(target);

        while(pending.TryPop(out var slot))
        {
            if(EqualityComparer<TSlot>.Default.Equals(source, slot))
            {
                return true;
            }

            if(visited.Add(slot) && outgoing.TryGetValue(slot, out var targets))
            {
                foreach(var next in targets)
                {
                    pending.Push(next);
                }
            }
        }

        return false;
    }
}