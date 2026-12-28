using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Holdings = System.Collections.Immutable.ImmutableDictionary<Mist.ProgramModel.Model.LocalVariable, System.Collections.Immutable.ImmutableHashSet<Mist.ProgramAnalysis.Handling.Held>>;

namespace Mist.ProgramAnalysis.Handling;

/// <summary>
/// Which captured locals a state can answer for. A function that is only ever called where its name is in scope finds and leaves
/// the same locals the caller sees. One that is a value or async is loose: it may run at any time, so nothing is sure of a local it
/// writes, and it may keep the locals of an earlier round of a loop or an earlier call, so nothing is sure of those where it runs.
/// Where such a function calls a local that comes to name another function, what that does to the fields is not known either.
/// </summary>
internal sealed partial class HeldValues
{
    private readonly HashSet<object> loose = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<object> renewed = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<object> rewritten = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<object> unsettled = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<object> writtenOnce = new(ReferenceEqualityComparer.Instance);

    private bool IsShifting => loose.Any(function => reachOf.TryGetValue(function, out var reach) && reach.Names.Any(name => !reach.Own.Contains(name) && IsShiftingFunction(name)));

    private bool IsShiftingFunction(object name)
    {
        return (rewritten.Contains(name) || renewed.Contains(name)) && DelegateShape.Of(name is Parameter parameter ? parameter.Type : ((LocalVariable)name).Type) is not null;
    }

    private void FindLoose(object root, FlowGraph graph)
    {
        if(!IsOrdered || written.Count == 0)
        {
            return;
        }

        var nodes = BodyWalker.DescendantsAndSelf(root).ToList();
        var lifted = nodes.OfType<AsyncExpression>().SelectMany(Captures.Inside).ToHashSet(ReferenceEqualityComparer.Instance);
        var called = nodes.OfType<InvocationExpression>().Where(call => !lifted.Contains(call)).Select(call => call.Receiver).ToHashSet<object>(ReferenceEqualityComparer.Instance);
        var values = nodes.OfType<LocalReferenceExpression>().Where(reference => !called.Contains(reference)).Select(reference => reference.Local).ToHashSet(ReferenceEqualityComparer.Instance);
        var named = new Dictionary<object, object>(ReferenceEqualityComparer.Instance);

        foreach(var declaration in nodes.OfType<LocalDeclarationStatement>())
        {
            if(declaration is { Local: { IsRef: false } local, Initializer: { } initializer } && !values.Contains(local) && Operands.Unwrapped(initializer) is LambdaExpression { IsAsync: false } lambda)
            {
                named[local] = lambda;
            }
        }

        var pending = new Stack<object>(written.Keys.Where(function => function is Method { Modifiers.IsAsync: true } || (function is Expression && !named.ContainsValue(function)))
            .Concat(lifted.SelectMany(node => CalledMember.ClosedAt(node, enclosing)).Select(call => call.LocalFunction).OfType<object>())
            .Concat(nodes.OfType<FunctionReferenceExpression>().Where(group => !called.Contains(group)).Select(group => CalledMember.ClosedAt(group, null).First().LocalFunction).OfType<object>()));

        while(pending.TryPop(out var function))
        {
            if(loose.Add(function) && reachOf.TryGetValue(function, out var reach))
            {
                foreach(var name in reach.Written)
                {
                    _ = unsettled.Add(name) ? writtenOnce.Add(name) : writtenOnce.Remove(name);
                }

                foreach(var next in reach.Functions.Concat(reach.Names.Where(named.ContainsKey).Select(name => named[name])))
                {
                    pending.Push(next);
                }
            }
        }

        rewritten.UnionWith(nodes.SelectMany(LocalsWrittenAt));
        renewed.UnionWith(reachOf.Values.SelectMany(reach => reach.Own).Concat(DeclaredInLoops(graph)).Where(captured.Contains));
        unsettled.UnionWith(shared);
        writtenOnce.ExceptWith(shared.Concat(renewed));
    }

    private static IEnumerable<object> DeclaredInLoops(FlowGraph graph)
    {
        return graph.Blocks.Where(block => block.Steps.Any(isDeclaring) && Following(block).Contains(block))
            .SelectMany(block => block.Steps).Where(isDeclaring).Select(step => Named(step.Variable!));

        static bool isDeclaring(FlowStep step)
        {
            return step is { Kind: FlowStepKind.Declare or FlowStepKind.Introduce or FlowStepKind.Bind, Variable: not null };
        }
    }

    private IEnumerable<object> LocalsWrittenAt(object node)
    {
        return WrittenAt(node, enclosing).SelectMany(StoragesOf).OfType<LocalVariable>().Select(Named);
    }

    private static IEnumerable<Expression> WrittenAt(object node, MistType? enclosing)
    {
        return node switch
        {
            AssignmentExpression assignment => Deconstructions.Pairs(assignment).Select(pair => pair.Target),
            CompoundAssignmentExpression compound => [compound.Target],
            SwapExpression or ReplaceExpression => SourceWrite.Exchanged(node),
            LocalDeclarationStatement { Local.IsRef: true, Initializer: { } referent } => [referent],
            RefRebindStatement rebind => [rebind.Source],
            _ => CalledMember.Of(node, enclosing, static _ => AccessDirection.Read).SelectMany(called => called.Arguments).Where(argument => argument.IsByWritableReference).Select(argument => argument.Value),
        };
    }

    private Holdings WithoutRenewed(object function, Holdings entry)
    {
        return !loose.Contains(function) ? entry
            : renewed.Where(name => !reachOf[function].Own.Contains(name)).Aggregate(entry, (current, name) => name is Parameter ? current.SetItem(SureOf(name), Held.Nothing) : current.Remove(SureOf(name)));
    }
}