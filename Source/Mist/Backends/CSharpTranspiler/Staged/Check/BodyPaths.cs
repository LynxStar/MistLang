using System.Collections.Immutable;
using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.Backends.CSharpTranspiler.Staged.Facts.Provisional;
using Mist.Backends.CSharpTranspiler.Staged.Requests;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Staged.Check;

/// <summary>
/// Rules 1 and 3 speak of every path, so the steps are run on states that record, per local, whether it is declared and
/// holds a value, and per owed value, whether its release is still owed. Two paths stay apart only while a temporary
/// truth value or an ownership flag that a later step still reads tells them apart; the flag that guards a release and
/// the test that guards a pattern binding are such values, and without them the guarded step would be judged on paths
/// that never reach it.
/// </summary>
internal sealed partial class BodyPaths(BodyRequest request, LoweredBody body, Action<BodyRule, string> report, LoweredFunction? nested = null)
{
    private const int Limit = 1 << 16;

    private const char Undeclared = 'U';

    private const char Unset = 'D';

    private const char Set = 'A';

    private const char Yes = 'T';

    private const char No = 'F';

    private const char Idle = 'n';

    private const char Owed = 'o';

    private const char Done = 'r';

    private enum Exit
    {
        Next,
        Return,
        Break,
        Continue,
        Throw,
    }

    private sealed class Flow
    {
        private readonly HashSet<string>[] exits = [[], [], [], [], []];

        public HashSet<string> this[Exit exit] => exits[(int)exit];

        public int Count => exits.Sum(states => states.Count);

        public void Absorb(Flow other, bool next = true)
        {
            foreach(var exit in Exits)
            {
                if(next || exit != Exit.Next)
                {
                    this[exit].UnionWith(other[exit]);
                }
            }
        }
    }

    private static readonly ImmutableArray<Exit> Exits = [.. Enum.GetValues<Exit>()];

    private readonly ReleaseDuties duties = request.Duties;

    private (int Slot, LoweredLocal Local)[] tracked = [];

    public void Check()
    {
        var entered = body.Self is { } self ? body.Parameters.Append(self).ToList() : [.. body.Parameters, .. nested?.Captures ?? []];
        entered.ForEach(local => _ = SlotOf(local));
        Index(body.Block, null, nested is null && request.Method is MemberBody { Origin: MemberType });
        Plan();
        tracked = [.. slots.Where(entry => Tracks(entry.Key)).Select(entry => (entry.Value, entry.Key))];

        var cells = new char[slots.Count + held.Count];
        Array.Fill(cells, Undeclared);
        entered.ForEach(local => cells[slots[local]] = Set);
        foreach(var duty in held.Values)
        {
            cells[duty.Slot] = duty.WholeBody && duty.Flag is null ? Owed : Idle;
        }

        var flow = Scoped(body.Block, [new string(cells)]);
        foreach(var exit in Exits)
        {
            foreach(var duty in held.Values.Where(duty => duty.WholeBody && flow[exit].Any(state => state[duty.Slot] == Owed)))
            {
                report(BodyRule.ReleasedExactlyOnce, $"{duty.Name} is not released {Way(exit)}");
            }
        }

        foreach(var duty in held.Values.Where(duty => duties.Builds(duty.Key)
            && flow[Exit.Next].Concat(flow[Exit.Return]).Any(state => state[duty.Slot] == Done)))
        {
            report(BodyRule.ReleasedExactlyOnce, $"{duty.Name} is released though the constructor returns the value that holds it");
        }

        foreach(var function in functions)
        {
            var inner = new LoweredBody(function.Origin, function.Parameters, null, function.Block, body.References);
            new BodyPaths(request, inner, report, function).Check();
        }
    }

    private static string Way(Exit exit)
    {
        return exit switch
        {
            Exit.Next => "where its scope ends",
            Exit.Return => "when a step returns",
            Exit.Break => "when a step breaks out of the loop",
            Exit.Continue => "when a step continues the loop",
            _ => "when a step throws",
        };
    }

    private Flow Run(LoweredStatement step, HashSet<string> entering)
    {
        var states = Forgetting(entering, order[step]);
        Flow flow;
        switch(step)
        {
            case LoweredBlock block:
                flow = Scoped(block, states);
                break;

            case Branch branch:
                flow = Branched(branch, states);
                break;

            case Loop loop:
                flow = Looped(loop, states);
                break;

            case OnExit exit:
                flow = Cleaned(exit, states);
                break;

            default:
                flow = new Flow();
                foreach(var state in states)
                {
                    Step(step, state.ToCharArray(), flow);
                }

                break;
        }

        return flow.Count <= Limit ? flow
            : throw new InvalidOperationException($"BodyPaths stopped: more than {Limit} paths stay apart at one step of {request.Method.Name}.");
    }

    private HashSet<string> Forgetting(HashSet<string> states, int at)
    {
        var kept = new HashSet<string>();
        foreach(var state in states)
        {
            char[]? cells = null;
            foreach(var (slot, local) in tracked)
            {
                if(state[slot] is Yes or No && lastRead.GetValueOrDefault(local, -1) < at)
                {
                    cells ??= state.ToCharArray();
                    cells[slot] = Set;
                }
            }

            _ = kept.Add(cells is null ? state : new string(cells));
        }

        return kept;
    }

    private Flow Sequence(List<LoweredStatement> steps, HashSet<string> entering)
    {
        var flow = new Flow();
        var states = entering;
        foreach(var step in steps)
        {
            if(states.Count == 0)
            {
                break;
            }

            var after = Run(step, states);
            flow.Absorb(after, next: false);
            states = after[Exit.Next];
        }

        flow[Exit.Next].UnionWith(states);
        return flow;
    }

    private Flow Scoped(LoweredBlock block, HashSet<string> entering)
    {
        var flow = Sequence(block.Statements, entering);
        var locals = declared[block];
        if(locals.Count == 0)
        {
            return flow;
        }

        var left = new Flow();
        foreach(var exit in Exits)
        {
            foreach(var state in flow[exit])
            {
                var cells = state.ToCharArray();
                foreach(var local in locals)
                {
                    if(held.TryGetValue(local, out var duty))
                    {
                        if(cells[duty.Slot] == Owed)
                        {
                            report(BodyRule.ReleasedExactlyOnce, $"{duty.Name} is not released {Way(exit)}");
                        }

                        cells[duty.Slot] = Idle;
                    }

                    cells[slots[local]] = Undeclared;
                }

                _ = left[exit].Add(new string(cells));
            }
        }

        return left;
    }

    private Flow Branched(Branch branch, HashSet<string> entering)
    {
        var then = new HashSet<string>();
        var otherwise = new HashSet<string>();
        var tested = Tested(branch.Condition);
        foreach(var state in entering)
        {
            var cells = state.ToCharArray();
            Read(branch.Condition, cells);
            var known = branch.Condition is Constant { Value: bool constant } ? constant ? Yes : No
                : tested is null ? Set : cells[slots[tested]];
            foreach(var taken in new[] { true, false })
            {
                if(known == (taken ? No : Yes))
                {
                    continue;
                }

                var arm = (char[])cells.Clone();
                if(tested is not null && known == Set)
                {
                    arm[slots[tested]] = taken ? Yes : No;
                }

                if(tested is not null && presence.TryGetValue(tested, out var test) && test.Present != taken
                    && held.TryGetValue(test.Subject, out var absent) && arm[absent.Slot] == Owed)
                {
                    arm[absent.Slot] = Idle;
                }

                _ = (taken ? then : otherwise).Add(new string(arm));
            }
        }

        var flow = Scoped(branch.Then, then);
        if(branch.Otherwise is { } block)
        {
            flow.Absorb(Scoped(block, otherwise));
        }
        else
        {
            flow[Exit.Next].UnionWith(otherwise);
        }

        return flow;
    }

    private static LoweredLocal? Tested(Operand condition)
    {
        return condition is LocalValue read && Tracks(read.Local) ? read.Local : null;
    }

    private Flow Looped(Loop loop, HashSet<string> entering)
    {
        var flow = new Flow();
        var seen = new HashSet<string>();
        var pending = entering;
        while(pending.Count > 0)
        {
            seen.UnionWith(pending);
            var round = Scoped(loop.Body, pending);
            flow[Exit.Return].UnionWith(round[Exit.Return]);
            flow[Exit.Throw].UnionWith(round[Exit.Throw]);
            flow[Exit.Next].UnionWith(round[Exit.Break]);
            pending = [.. round[Exit.Next].Concat(round[Exit.Continue]).Where(state => !seen.Contains(state))];
        }

        return flow;
    }

    private Flow Cleaned(OnExit scope, HashSet<string> entering)
    {
        var during = Scoped(scope.During, entering);
        var flow = new Flow();
        foreach(var way in Exits)
        {
            if(during[way].Count == 0)
            {
                continue;
            }

            var cleanup = Scoped(scope.Cleanup, during[way]);
            flow[way].UnionWith(cleanup[Exit.Next]);
            flow.Absorb(cleanup, next: false);
        }

        return flow;
    }
}