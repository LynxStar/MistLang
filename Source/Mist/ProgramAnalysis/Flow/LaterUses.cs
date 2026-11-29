using System.Runtime.CompilerServices;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Flow;

/// <summary>
/// Whether a local is used on some path after a step, before that path declares, binds or assigns it again. A use is a read
/// of it, or a context read that names it. A local a nested body names, or one whose value is stored where no local of this
/// graph holds it, may be read at any later point, and a local carries on in every local made from it that can hold a lease
/// or a task. A path that leaves a graph the local is not declared in counts as a use, since the frame around it may read it.
/// </summary>
internal static class LaterUses
{
    private sealed record Index(
        Dictionary<FlowStep, List<(FlowBlock Block, int At)>> Positions, HashSet<LocalVariable> Declared, HashSet<LocalVariable> Kept,
        Dictionary<LocalVariable, HashSet<LocalVariable>> Derived);

    private static readonly ConditionalWeakTable<FlowGraph, Index> Indexes = [];

    public static bool After(FlowGraph graph, FlowStep step, LocalVariable local)
    {
        return After(graph, Indexes.GetValue(graph, Build), step, local, new HashSet<LocalVariable>(ReferenceEqualityComparer.Instance));
    }

    private static bool After(FlowGraph graph, Index index, FlowStep step, LocalVariable local, HashSet<LocalVariable> visiting)
    {
        return visiting.Add(local) && (index.Kept.Contains(local) || Reached(graph, index, step, local)
            || (index.Derived.TryGetValue(local, out var derived) && derived.Any(made => After(graph, index, step, made, visiting))));
    }

    private static bool Reached(FlowGraph graph, Index index, FlowStep step, LocalVariable local)
    {
        if(!index.Positions.TryGetValue(step, out var positions))
        {
            return true;
        }

        var visited = new HashSet<int>();
        var pending = new Stack<(FlowBlock Block, int At)>(positions.Select(position => (position.Block, position.At + 1)));

        while(pending.TryPop(out var current))
        {
            var (block, at) = current;
            var ended = false;
            for(var i = at; i < block.Steps.Count && !ended; i++)
            {
                if(Uses(block.Steps[i], local))
                {
                    return true;
                }

                ended = Defines(block.Steps[i], local);
            }

            if(ended)
            {
                continue;
            }

            if(ReferenceEquals(block, graph.Exit) && !index.Declared.Contains(local))
            {
                return true;
            }

            foreach(var next in block.Successors.Where(next => visited.Add(next.Ordinal)))
            {
                pending.Push((next, 0));
            }
        }

        return false;
    }

    private static Index Build(FlowGraph graph)
    {
        var positions = new Dictionary<FlowStep, List<(FlowBlock, int)>>();
        var declared = new HashSet<LocalVariable>(ReferenceEqualityComparer.Instance);
        var kept = new HashSet<LocalVariable>(ReferenceEqualityComparer.Instance);
        var derived = new Dictionary<LocalVariable, HashSet<LocalVariable>>(ReferenceEqualityComparer.Instance);
        foreach(var block in graph.Blocks)
        {
            for(var i = 0; i < block.Steps.Count; i++)
            {
                var step = block.Steps[i];
                if(!positions.TryGetValue(step, out var list))
                {
                    positions[step] = list = [];
                }

                list.Add((block, i));
                if(Declaring(step) is { } local)
                {
                    _ = declared.Add(local);
                }

                switch(step)
                {
                    case { Kind: FlowStepKind.Evaluate, Node: var nested } when graph.Nested.ContainsKey(nested):
                        kept.UnionWith(Named(nested));
                        break;
                    case { Kind: FlowStepKind.Evaluate, Node: AssignmentExpression { Target: LocalReferenceExpression { Local: var made }, Value: var value } }:
                        Derive(derived, value, made);
                        break;
                    case { Kind: FlowStepKind.Evaluate, Node: AssignmentExpression { Value: var stored } } when Carries(stored.Type):
                        kept.UnionWith(Named(stored));
                        break;
                    case { Kind: FlowStepKind.Declare, Node: LocalDeclarationStatement { Initializer: { } initializer, Local: var made } }:
                        Derive(derived, initializer, made);
                        break;
                    case { Kind: FlowStepKind.Introduce, Node: var supplier, Variable: { } made }:
                        Derive(derived, supplier, made);
                        break;
                }
            }
        }

        return new Index(positions, declared, kept, derived);
    }

    private static void Derive(Dictionary<LocalVariable, HashSet<LocalVariable>> derived, object source, LocalVariable made)
    {
        if(!made.IsRef && !Carries(made.Type))
        {
            return;
        }

        foreach(var named in Named(source).Where(named => !ReferenceEquals(named, made)))
        {
            if(!derived.TryGetValue(named, out var into))
            {
                derived[named] = into = new HashSet<LocalVariable>(ReferenceEqualityComparer.Instance);
            }

            _ = into.Add(made);
        }
    }

    private static bool Carries(IMistType type)
    {
        return OwnedTypes.IsOwnedValue(type, OwnedSlots.Clones) || TaskResult.Awaits(type);
    }

    private static bool Uses(FlowStep step, LocalVariable local)
    {
        if(step is { Kind: FlowStepKind.Evaluate, Node: LocalReferenceExpression reference } && ReferenceEquals(reference.Local, local))
        {
            return true;
        }

        var anchors = step.Kind == FlowStepKind.Evaluate ? OwnershipFlow.ContextAnchors(step).Prepend(step.Node) : OwnershipFlow.ContextAnchors(step);
        return anchors.SelectMany(FlowGraphs.Shared.Reads.ArgumentsOf).Any(pair => Named(pair.Argument).Contains(local));
    }

    private static IEnumerable<LocalVariable> Named(object node)
    {
        return BodyWalker.DescendantsAndSelf(node).OfType<LocalReferenceExpression>().Select(reference => reference.Local);
    }

    private static bool Defines(FlowStep step, LocalVariable local)
    {
        return ReferenceEquals(Declaring(step), local)
            || (step is { Kind: FlowStepKind.Evaluate, Node: AssignmentExpression { IsCoalescing: false, Target: LocalReferenceExpression target } } && ReferenceEquals(target.Local, local));
    }

    private static LocalVariable? Declaring(FlowStep step)
    {
        return step switch
        {
            { Kind: FlowStepKind.Declare, Node: LocalDeclarationStatement declaration } => declaration.Local,
            { Kind: FlowStepKind.Introduce or FlowStepKind.Bind or FlowStepKind.Enter, Variable: { } variable } => variable,
            _ => null,
        };
    }
}