namespace Mist.ProgramAnalysis.Flow;

internal interface IFlowLattice<TState>
{
    TState Join(TState left, TState right);

    bool Same(TState left, TState right);

    TState Transfer(TState state, FlowStep step);

    TState EnterUnreachable(TState state, int depth)
    {
        return state;
    }

    TState PrepareWiden(TState joined, TState incoming, FlowBlock header)
    {
        return joined;
    }

    TState Widen(TState previous, TState joined, int round)
    {
        return joined;
    }
}

/// <summary>
/// Reachability is separate from lattice state: a finite lattice can legitimately produce its bottom
/// value (all locals assigned is intersection's identity), so that value cannot also mean unreachable.
/// </summary>
internal sealed class FlowSolution<TState>
{
    private readonly FlowGraph graph;
    private readonly IFlowLattice<TState> lattice;
    private readonly TState[] entries;
    private readonly int[] regions;

    private FlowSolution(FlowGraph graph, IFlowLattice<TState> lattice, TState[] entries, int[] regions)
    {
        this.graph = graph;
        this.lattice = lattice;
        this.entries = entries;
        this.regions = regions;
    }

    public bool ReachesExit => Reaches(graph.Exit);

    public TState AtExit => entries[graph.Exit.Ordinal];

    public static FlowSolution<TState> Solve(FlowGraph graph, IFlowLattice<TState> lattice, TState entry)
    {
        return Solve(graph, lattice, entry, []);
    }

    public static FlowSolution<TState> Check(FlowGraph graph, IFlowLattice<TState> lattice, TState entry)
    {
        return Solve(graph, lattice, entry, graph.CheckingEntries);
    }

    private static FlowSolution<TState> Solve(FlowGraph graph, IFlowLattice<TState> lattice, TState entry, IReadOnlyList<(FlowSite From, FlowBlock To)> checkingEntries)
    {
        var count = graph.Blocks.Count;
        var entries = new TState[count];
        var reached = new bool[count];
        var queued = new bool[count];
        var changes = new int[count];
        var headers = new bool[count];
        foreach(var loop in graph.Loops)
        {
            headers[loop.Header.Ordinal] = true;
        }

        var outputs = new TState[count];
        var available = new bool[count];
        var predecessors = Enumerable.Range(0, count).Select(_ => new List<FlowBlock>()).ToArray();
        foreach(var source in graph.Blocks)
        {
            foreach(var target in source.Successors)
            {
                predecessors[target.Ordinal].Add(source);
            }
        }

        var order = new int[count];
        var regions = new int[count];
        var pending = new PriorityQueue<FlowBlock, int>();
        var sources = checkingEntries.Count == 0 ? null : checkingEntries.ToLookup(edge => edge.From.Block);
        var starts = new bool[count];
        var next = new List<(FlowSite From, FlowBlock To)>();
        var region = 1;
        var rank = count;
        start(graph.Entry, entry);
        settle();

        // Settle equally distant alternatives together. A checking path cannot feed a shorter path or a fresh continuation.
        while(next.Count > 0)
        {
            var candidates = next;
            next = [];
            region++;
            foreach(var (from, to) in candidates)
            {
                if(reached[to.Ordinal])
                {
                    continue;
                }

                var state = entries[from.Block.Ordinal];
                for(var i = 0; i < from.BeforeStep; i++)
                {
                    state = lattice.Transfer(state, from.Block.Steps[i]);
                }

                start(to, lattice.EnterUnreachable(state, region - 1));
            }

            settle();
        }

        return new FlowSolution<TState>(graph, lattice, entries, regions);

        void start(FlowBlock root, TState initial)
        {
            if(regions[root.Ordinal] == 0)
            {
                rank = ReversePostorder(root, order, regions, region, rank);
            }

            starts[root.Ordinal] = true;
            entries[root.Ordinal] = initial;
            reached[root.Ordinal] = true;
            queued[root.Ordinal] = true;
            pending.Enqueue(root, order[root.Ordinal]);
        }

        TState incoming(FlowBlock target, bool includeBackEdges)
        {
            var index = target.Ordinal;
            var hasInput = ReferenceEquals(target, graph.Entry);
            var joined = entry;
            foreach(var predecessor in predecessors[index])
            {
                var source = predecessor.Ordinal;
                if(regions[source] == region && available[source] && (includeBackEdges || order[source] < order[index]))
                {
                    joined = hasInput ? lattice.Join(joined, outputs[source]) : outputs[source];
                    hasInput = true;
                }
            }

            return joined;
        }

        void settle()
        {
            while(pending.TryDequeue(out var block, out _))
            {
                queued[block.Ordinal] = false;
                var state = entries[block.Ordinal];

                foreach(var step in block.Steps)
                {
                    state = lattice.Transfer(state, step);
                }

                if(available[block.Ordinal] && lattice.Same(outputs[block.Ordinal], state))
                {
                    continue;
                }

                if(!available[block.Ordinal] && sources is not null)
                {
                    next.AddRange(sources[block]);
                }

                outputs[block.Ordinal] = state;
                available[block.Ordinal] = true;
                foreach(var successor in block.Successors)
                {
                    var index = successor.Ordinal;
                    if(regions[index] != region || (region > 1 && starts[index]))
                    {
                        continue;
                    }

                    var joined = incoming(successor, includeBackEdges: true);
                    if(reached[index])
                    {
                        var previous = entries[index];
                        if(lattice.Same(joined, previous))
                        {
                            continue;
                        }

                        var round = ++changes[index];
                        if(headers[index])
                        {
                            joined = lattice.PrepareWiden(joined, incoming(successor, includeBackEdges: false), successor);
                            joined = lattice.Widen(previous, joined, round);
                        }

                        if(lattice.Same(joined, previous))
                        {
                            continue;
                        }
                    }

                    entries[index] = joined;
                    reached[index] = true;

                    if(!queued[index])
                    {
                        queued[index] = true;
                        pending.Enqueue(successor, order[index]);
                    }
                }
            }
        }
    }

    /// <summary>
    /// Each block's place in reverse postorder from the entry, so the worklist takes a block only once every predecessor that is
    /// not behind a back edge has settled. Successors are explored last first so a block's first successor -- the path a
    /// condition holds on -- comes ahead of its others.
    /// </summary>
    private static int ReversePostorder(FlowBlock root, int[] order, int[] regions, int region, int next)
    {
        var path = new Stack<(FlowBlock Block, int Remaining)>();
        regions[root.Ordinal] = region;
        path.Push((root, root.Successors.Count));

        while(path.TryPop(out var frame))
        {
            if(frame.Remaining == 0)
            {
                order[frame.Block.Ordinal] = --next;
                continue;
            }

            path.Push((frame.Block, frame.Remaining - 1));
            var successor = frame.Block.Successors[frame.Remaining - 1];
            if(regions[successor.Ordinal] == 0)
            {
                regions[successor.Ordinal] = region;
                path.Push((successor, successor.Successors.Count));
            }
        }

        return next;
    }

    public bool Reaches(FlowBlock block)
    {
        return regions[block.Ordinal] == 1;
    }

    public bool Checks(FlowBlock block)
    {
        return regions[block.Ordinal] != 0;
    }

    public TState At(FlowBlock block)
    {
        return entries[block.Ordinal];
    }

    public void ReplaySites(IEnumerable<FlowSite> sites, TState unreachable, Action<FlowSite, TState> at)
    {
        foreach(var blockSites in sites.GroupBy(site => site.Block))
        {
            var block = blockSites.Key;
            if(!Checks(block))
            {
                foreach(var written in blockSites)
                {
                    at(written, unreachable);
                }

                continue;
            }

            var state = At(block);
            var nextStep = 0;
            foreach(var written in blockSites.OrderBy(site => site.BeforeStep))
            {
                while(nextStep < written.BeforeStep)
                {
                    state = lattice.Transfer(state, block.Steps[nextStep]);
                    nextStep++;
                }

                at(written, state);
            }
        }
    }

    public void Replay(Action<TState, FlowStep> judge, Action<TState, TState, FlowStep>? afterTransfer = null)
    {
        foreach(var block in graph.Blocks)
        {
            if(!Checks(block))
            {
                continue;
            }

            var state = entries[block.Ordinal];

            foreach(var step in block.Steps)
            {
                var before = state;
                judge(before, step);
                state = lattice.Transfer(before, step);
                afterTransfer?.Invoke(before, state, step);
            }
        }
    }
}