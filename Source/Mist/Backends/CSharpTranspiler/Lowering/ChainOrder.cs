using System.Collections.Immutable;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// Orders the items of a walk by the chains that lead to them, so that a chain which grows without end reaches its limit
/// before the items around it are followed.
/// <para>
/// An item grows its chain when it is larger than every item of its own kind before it on the chain. The steps between
/// it and the last record of its kind are then the way the chain grew, and the chain tries the same steps again first:
/// an item reached by repeating them is as near as the item that grew, and every other item is one step further away.
/// </para>
/// <para>
/// Several orders take turns, and an order keeps its turn for as long as what it hands out grows or repeats. One hands
/// out the item nearest to where its chain last grew, whichever chain that is. Each of the others belongs to one written
/// step that has grown a chain, and stays with the chain which that step grew most often and first. A program writes few
/// such steps, however many chains they start, so the search for how a chain grows again is paid once for each of them
/// and not once for every chain, and a step whose chains have stopped growing does not hold up the others. Among equals
/// every order takes the largest item, then the one found last. Sizes are compared only within a kind, which keeps the
/// order free of how each kind spells its items. All of this orders the work and never ends it.
/// </para>
/// </summary>
internal sealed class ChainOrder<T>
{
    private static readonly object NoStep = new();

    private static readonly Chain Start = new(
        ImmutableDictionary.Create<object, (int Size, int At)>(ReferenceEqualityComparer.Instance), null, 0, [], 0, NoStep, 0, 0, 0);

    private readonly Order nearest = new();
    private readonly Dictionary<object, Order> byGrowingStep = new(ReferenceEqualityComparer.Instance);
    private readonly List<Order> orders;

    private Chain current = Start;

    private long found;

    private int turn;

    public ChainOrder()
    {
        orders = [nearest];
    }

    public bool Any => nearest.Waiting > 0;

    /// <summary>
    /// Adds an item that the item handed out last leads to by the given step, or one that starts a chain when none was
    /// handed out. A step is a use as written, the same whatever it is closed over.
    /// </summary>
    public void Add(T item, object kind, int size, object? step = null)
    {
        var chain = current.After(kind, size, step, found);
        if(!byGrowingStep.TryGetValue(chain.GrownBy, out var staying))
        {
            staying = new Order();
            byGrowingStep[chain.GrownBy] = staying;
            orders.Add(staying);
        }

        var entry = new Entry(item, chain, staying);
        var older = -found++;
        nearest.Add(entry, (chain.Away, -chain.Growth, chain.GrownAt, -size, older));
        staying.Add(entry, (-chain.Growth, chain.GrownAt, chain.Away, -size, older));
    }

    public T Next()
    {
        if(current.Away > 0 || orders[turn].Waiting == 0)
        {
            do
            {
                turn = (turn + 1) % orders.Count;
            }
            while(orders[turn].Waiting == 0);
        }

        var entry = orders[turn].Take();
        entry.IsTaken = true;
        nearest.Waiting--;
        entry.Staying.Waiting--;
        current = entry.Chain;
        return entry.Item;
    }

    private sealed class Entry(T item, Chain chain, Order staying)
    {
        public T Item { get; } = item;

        public Chain Chain { get; } = chain;

        public Order Staying { get; } = staying;

        public bool IsTaken { get; set; }
    }

    /// <summary>One order over the items. An item waits in two of them, so each skips what the other handed out.</summary>
    private sealed class Order
    {
        private readonly PriorityQueue<Entry, (long First, long Second, long Third, long Smaller, long Older)> queue = new();

        public int Waiting { get; set; }

        public void Add(Entry entry, (long First, long Second, long Third, long Smaller, long Older) place)
        {
            queue.Enqueue(entry, place);
            Waiting++;
        }

        public Entry Take()
        {
            var entry = queue.Dequeue();
            while(entry.IsTaken)
            {
                entry = queue.Dequeue();
            }

            return entry;
        }
    }

    private sealed record Steps(object? Step, Steps? Before);

    /// <summary>
    /// What a chain remembers at one of its items: the largest size of each kind and where it was set, the steps taken,
    /// the way it grew last and how much of that it has repeated since, the step that grew it last and when, how often it
    /// grew, and how many steps it is away from repeating its way.
    /// </summary>
    private sealed record Chain(
        ImmutableDictionary<object, (int Size, int At)> Records, Steps? Taken, int Length, IReadOnlyList<object?> Way, int Repeated,
        object GrownBy, long GrownAt, int Growth, int Away)
    {
        public Chain After(object kind, int size, object? step, long now)
        {
            var taken = new Steps(step, Taken);
            var length = Length + 1;
            var repeats = step is not null && Repeated < Way.Count && ReferenceEquals(Way[Repeated], step);
            var repeated = repeats ? Repeated + 1 : Way.Count;

            if(!Records.TryGetValue(kind, out var record))
            {
                return this with { Records = Records.SetItem(kind, (size, length)), Taken = taken, Length = length, Repeated = repeated, Away = 0 };
            }

            if(size <= record.Size)
            {
                return this with { Taken = taken, Length = length, Repeated = repeated, Away = repeats ? Away : Away + 1 };
            }

            var way = new object?[length - record.At];
            var each = taken;
            for(var index = way.Length - 1; index >= 0; index--)
            {
                way[index] = each!.Step;
                each = each.Before;
            }

            return new Chain(
                Records.SetItem(kind, (size, length)), taken, length, way, 0,
                step ?? NoStep, now, Growth + 1, 0);
        }
    }
}