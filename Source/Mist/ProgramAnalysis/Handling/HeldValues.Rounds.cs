using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;
using Holdings = System.Collections.Immutable.ImmutableDictionary<Mist.ProgramModel.Model.LocalVariable, System.Collections.Immutable.ImmutableHashSet<Mist.ProgramAnalysis.Handling.Held>>;

namespace Mist.ProgramAnalysis.Handling;

/// <summary>
/// The locals that are new in each round of a loop or each call of a function. A function that outlives the round or the call
/// keeps the ones it captured, and a state says only what the current ones hold, so nothing is known of them where such a
/// function runs.
/// </summary>
internal sealed partial class HeldValues
{
    private readonly HashSet<LocalVariable> renewed = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<object> outliving = new(ReferenceEqualityComparer.Instance);

    private void FindRenewed(object root, FlowGraph graph)
    {
        if(captured.Count == 0)
        {
            return;
        }

        var names = reachOf.Values.SelectMany(reach => reach.Own).ToHashSet(ReferenceEqualityComparer.Instance);

        foreach(var block in graph.Blocks)
        {
            var declared = block.Steps.Where(step => step.Kind is FlowStepKind.Declare or FlowStepKind.Introduce or FlowStepKind.Bind)
                .Select(step => step.Variable).OfType<LocalVariable>().Select(Named).Where(captured.Contains).ToList();

            if(declared.Count > 0 && Following(block).Contains(block))
            {
                names.UnionWith(declared);
            }
        }

        var nodes = BodyWalker.DescendantsAndSelf(root).ToList();
        renewed.UnionWith(nodes.OfType<LocalReferenceExpression>().Select(reference => reference.Local).Where(local => names.Contains(Named(local)) && captured.Contains(Named(local))));
        FindOutliving(nodes, renewed.Select(Named).ToHashSet(ReferenceEqualityComparer.Instance));
    }

    private void FindOutliving(IReadOnlyList<object> nodes, HashSet<object> names)
    {
        var given = nodes.OfType<LocalDeclarationStatement>().Where(declaration => declaration.Initializer is not null).Select(declaration => (declaration.Local, Value: declaration.Initializer!))
            .Concat(nodes.OfType<AssignmentExpression>().SelectMany(Deconstructions.Pairs).Where(pair => pair.Target is LocalReferenceExpression).Select(pair => (((LocalReferenceExpression)pair.Target).Local, pair.Value)))
            .Where(pair => IsFunction(pair.Local) && !names.Contains(Named(pair.Local))).ToList();
        int before;

        do
        {
            before = outliving.Count + names.Count;
            outliving.UnionWith(reachOf.Where(entry => entry.Value.Names.Any(name => !entry.Value.Own.Contains(name) && names.Contains(name)) || entry.Value.Functions.Any(outliving.Contains)).Select(entry => entry.Key));
            names.UnionWith(given.Where(pair => Operands.Selected(pair.Value).Any(value => value is LocalReferenceExpression { Local: var local } ? names.Contains(Named(local)) : IsOutliving(value))).Select(pair => Named(pair.Local)));
        }
        while(outliving.Count + names.Count > before);
    }

    private bool IsOutliving(object function)
    {
        return outliving.Contains(function is FunctionReferenceExpression group ? CalledMember.ClosedAt(group, null).First().LocalFunction ?? function : function);
    }

    private Holdings WithoutRenewed(Holdings state)
    {
        return IsAwaited(state) ? state : renewed.Aggregate(state, (current, local) => current.SetItem(local, Held.Nothing).SetItem(SlotOf(local), [new Held(Held.Anything)]));
    }
}
