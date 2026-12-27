using System.Collections.Immutable;
using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;

namespace Mist.Backends.CSharpTranspiler.Staged.Waits;

internal sealed record AnalyzedProgram(ClosedProgram Program, ImmutableHashSet<MethodKey> Waiting, ImmutableHashSet<IMistType> WaitingFunctions);

/// <summary>
/// A member waits when a step of its own does, or when it calls a waiting member or a function value whose type some
/// waiting function was made as. A function made inside a body is asked separately: making it does not wait. Once the
/// set is settled, each call that waits becomes a <see cref="Suspend"/>, so later stages find every wait as a step.
/// </summary>
internal static class WaitAnalysis
{
    public static AnalyzedProgram Run(ClosedProgram program)
    {
        var members = program.Declarations.SelectMany(type => type.Members).ToList();
        var facts = new List<(object Node, bool Waits, IEnumerable<object> Needs)>();
        foreach(var member in members)
        {
            var key = member.Signature.Key;
            Scan(key, key.Declaration.Modifiers.IsAsync, member.Body.Block, facts);
        }

        var waiting = Propagate(facts);
        var rewrite = new Rewriter(waiting);
        var declarations = program.Declarations.Select(type => type with
        {
            Members = [.. type.Members.Select(member => member with { Body = rewrite.Body(member.Body) })],
        });
        return new AnalyzedProgram(program with { Declarations = [.. declarations] }, [.. waiting.OfType<MethodKey>()],
            waiting.OfType<Made>().Select(made => made.Type).ToImmutableHashSet(Defaultability.ClosingComparer));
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

    public static void Scan(object node, bool declared, LoweredBlock block, List<(object Node, bool Waits, IEnumerable<object> Needs)> facts)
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

    private sealed class Rewriter(ImmutableHashSet<object> waiting)
    {
        public LoweredBody Body(LoweredBody body)
        {
            return new LoweredBody(body.Origin, body.Parameters, body.Self, Block(body.Block), body.References);
        }

        private LoweredBlock Block(LoweredBlock block)
        {
            var copy = new LoweredBlock(block.Origin);
            copy.Statements.AddRange(block.Statements.Select(Step));
            return copy;
        }

        private LoweredStatement Step(LoweredStatement step)
        {
            return step switch
            {
                LoweredBlock block => Block(block),
                Declare { Initial: { } initial } declare when Waits(initial) => new Suspend(declare.Origin, initial, declare.Local),
                Declare { Initial: { } initial } declare => new Declare(declare.Origin, declare.Local, Made(initial)),
                Evaluate evaluate when Waits(evaluate.Operation) => new Suspend(evaluate.Origin, evaluate.Operation, null),
                Evaluate evaluate => new Evaluate(evaluate.Origin, Made(evaluate.Operation)),
                Branch branch => new Branch(branch.Origin, branch.Condition, Block(branch.Then), branch.Otherwise is null ? null : Block(branch.Otherwise)),
                Loop loop => new Loop(loop.Origin, Block(loop.Body)),
                OnExit held => new OnExit(held.Origin!, Block(held.During), Block(held.Cleanup)),
                Release release => new Release(release.Origin!, release.Target, Block(release.Action)),
                _ => step,
            };
        }

        private bool Waits(Operation operation)
        {
            return operation switch
            {
                Call call => !call.Target.Declaration.Modifiers.IsAsync && waiting.Contains(call.Target),
                Invoke invoke => waiting.Contains(new Made(invoke.Function.Type)),
                _ => false,
            };
        }

        private Operation Made(Operation operation)
        {
            return operation switch
            {
                MakeFunction made => new MakeFunction(made.Origin!, Function(made.Function, waiting.Contains(new Made(made.Type))), made.Type),
                Start started => new Start(started.Origin!, Function(started.Work, false), started.Type),
                _ => operation,
            };
        }

        private LoweredFunction Function(LoweredFunction function, bool typed)
        {
            return new LoweredFunction(function.Origin, function.Parameters, Block(function.Block), function.Result, function.Captures,
                typed || waiting.Contains(function));
        }
    }
}