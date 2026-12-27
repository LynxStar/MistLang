using System.Collections.Immutable;
using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;

namespace Mist.Backends.CSharpTranspiler.Staged.Facts.Provisional;

/// <summary>
/// A member waits when a step of its own does, or when it calls a waiting member or a function value whose type some
/// waiting function was made as. A function made inside a body is asked separately: making it does not wait. Once the
/// set is settled, each call that waits becomes a <see cref="Suspend"/>, so later stages find every wait as a step.
/// </summary>
internal sealed class WaitGraph(ImmutableHashSet<object> waiting) : IWaitFacts
{
    public ImmutableHashSet<MethodKey> Members { get; } = [.. waiting.OfType<MethodKey>()];

    public ImmutableHashSet<IMistType> Types { get; } = waiting.OfType<Made>().Select(made => made.Type).ToImmutableHashSet(Defaultability.ClosingComparer);

    public static WaitGraph Of(ClosedProgram program)
    {
        var members = program.Declarations.SelectMany(type => type.Members).ToList();
        var facts = new List<(object Node, bool Waits, IEnumerable<object> Needs)>();
        foreach(var member in members)
        {
            var key = member.Signature.Key;
            Scan(key, key.Declaration.Modifiers.IsAsync, member.Body.Block, facts);
        }

        return new WaitGraph(Propagate(facts));
    }

    public bool Waits(LoweredFunction function, IMistType? type)
    {
        return (type is not null && waiting.Contains(new Made(type))) || waiting.Contains(function);
    }

    public bool Suspends(Operation operation)
    {
        return operation switch
        {
            Call call => !call.Target.Declaration.Modifiers.IsAsync && waiting.Contains(call.Target),
            Invoke invoke => waiting.Contains(new Made(invoke.Function.Type)),
            _ => false,
        };
    }

    public static ImmutableHashSet<T> Propagate<T>(IEnumerable<(T Node, bool Waits, IEnumerable<T> Needs)> facts)
        where T : notnull
    {
        var dependents = new Dictionary<T, List<T>>();
        var pending = new Queue<T>();
        foreach(var (node, waits, needs) in facts)
        {
            if(waits)
            {
                pending.Enqueue(node);
            }

            foreach(var needed in needs)
            {
                if(!dependents.TryGetValue(needed, out var incoming))
                {
                    dependents.Add(needed, incoming = []);
                }

                incoming.Add(node);
            }
        }

        var waiting = ImmutableHashSet.CreateBuilder<T>();
        while(pending.TryDequeue(out var node))
        {
            if(waiting.Add(node) && dependents.TryGetValue(node, out var incoming))
            {
                incoming.ForEach(pending.Enqueue);
            }
        }

        return waiting.ToImmutable();
    }

    private static void Scan(object node, bool declared, LoweredBlock block, List<(object Node, bool Waits, IEnumerable<object> Needs)> facts)
    {
        var needs = new List<object>();
        var waits = declared;
        foreach(var step in StepWalk.Statements(block))
        {
            waits |= step is Suspend;
            switch(step is DelegateConstruction chain ? null : StepWalk.OperationOf(step))
            {
                case Call call when !call.Target.Declaration.Modifiers.IsAsync:
                    needs.Add(call.Target);
                    break;

                case GetProperty get:
                    needs.Add(get.Target);
                    break;

                case Construct { Target: { } constructor }:
                    needs.Add(constructor);
                    break;

                case Invoke invoke:
                    needs.Add(new Made(invoke.Function.Type));
                    break;

                case MakeFunction made:
                    Scan(made.Function, false, made.Function.Block, facts);
                    facts.Add((new Made(made.Type), false, [made.Function]));
                    break;

                case Start started:
                    Scan(started.Work, false, started.Work.Block, facts);
                    break;
            }

            if(step is DelegateConstruction delegated)
            {
                needs.Add(delegated.Target);
            }
        }

        facts.Add((node, waits, needs));
    }

    private sealed record Made(IMistType Type)
    {
        public bool Equals(Made? other)
        {
            return other is not null && Defaultability.ClosingComparer.Equals(Type, other.Type);
        }

        public override int GetHashCode()
        {
            return Defaultability.ClosingComparer.GetHashCode(Type);
        }
    }
}