using System.Collections.Immutable;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Facts;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

internal sealed partial class FactFlow
{
    private FactState FollowObjects(FactState state, FlowStep step)
    {
        var operation = step switch
        {
            { Kind: FlowStepKind.Run, Node: CompoundAssignmentExpression compound } => SourceWrite.Of(compound).Target,
            { Kind: FlowStepKind.Evaluate } => step.Node,
            _ => null,
        };
        if(operation is null)
        {
            return state;
        }

        if(!state.Controlled.IsEmpty)
        {
            foreach(var receiver in ObjectReach.Written(operation, effects))
            {
                if(Named(reading.Evaluated(ref state, receiver)) is { } written)
                {
                    state = Forget(state, written);
                }
            }

            if(step.Kind == FlowStepKind.Evaluate && step.Node is Expression occurrence && Named(state.Results.GetValueOrDefault(occurrence)) is { } held
                && state.Controlled.Contains(held))
            {
                state = !holders.Objects.Keeps(occurrence) ? Release(state, held)
                    : holders.Objects.MayWriteByIterating(occurrence) ? Forget(state, held) : state;
            }
        }

        return step.Node is NewExpression creation && Named(state.Results.GetValueOrDefault(creation)) is { } built
            && holders.Objects.Keeps(creation) && ObjectMembers.BuildsPrivate(flowGraphs.ReceiverEscapes, creation)
            ? state with { Controlled = state.Controlled.Add(built) } : state;
    }

    private FactState ForgetStructReceiver(FactState state, object? operation)
    {
        var receiver = operation switch
        {
            InvocationExpression call => ProgramAnalysis.Operands.ReceiverOf(call),
            MemberAccessExpression access => access.Receiver,
            IndexExpression index => index.Receiver,
            ExtensionPropertyAccessExpression extension => extension.Receiver,
            _ => null,
        };
        return receiver is LocalReferenceExpression { Local: var local } && holders.OwnsStruct(local) ? ForgetMembers(state, local) : state;
    }

    private static FactState ForgetMembers(FactState state, LocalVariable local)
    {
        return state.Bindings.Get(local) is { } written ? Forget(state, written) : state;
    }

    // A written element's count is read before the value stored in it, so the index ends the facts as well as the store.
    private FactState ForgetImplicitReceivers(FactState state, FlowStep step)
    {
        var calling = step switch
        {
            { Kind: FlowStepKind.Match or FlowStepKind.End, SelectionTarget: { } selection } => selection,
            { Kind: FlowStepKind.Run, Node: ForEachStatement or IsPatternExpression } => step.Node,
            { Kind: FlowStepKind.Evaluate or FlowStepKind.Assume } => step.Node,
            _ => null,
        };
        if(calling is null)
        {
            return state;
        }

        state = ImplicitlyWritten(calling).Aggregate(state, ForgetMembers);
        return countedIndexes.TryGetValue(calling, out var index) ? ImplicitlyWritten(index).Aggregate(state, ForgetMembers) : state;
    }

    private List<LocalVariable> ImplicitlyWritten(object node)
    {
        if(!implicitlyWritten.TryGetValue(node, out var written))
        {
            written = [.. ImplicitReceiverCalls.Of(node)
                .Where(call => ProgramAnalysis.Operands.Unwrapped(call.Receiver) is LocalReferenceExpression { Local: var local } && holders.OwnsStruct(local)
                    && !effects.KeepsReceiver(call.Member))
                .Select(call => ((LocalReferenceExpression)ProgramAnalysis.Operands.Unwrapped(call.Receiver)).Local).Distinct()];
            implicitlyWritten.Add(node, written);
        }

        return written;
    }

    private static Dictionary<object, IndexExpression> CountedIndexes(FlowGraph? graph)
    {
        var indexes = new Dictionary<object, IndexExpression>(ReferenceEqualityComparer.Instance);
        foreach(var index in graph?.Blocks.SelectMany(block => block.Steps).Select(step => ImplicitReceiverCalls.CountedIndex(step.Node)).OfType<IndexExpression>() ?? [])
        {
            indexes[index.Index] = index;
        }

        return indexes;
    }

    private static Value? Named(Term? term)
    {
        return term is { Constant.IsZero: true, Variables: [var value] } && term.Multipliers[0].IsOne ? value : null;
    }

    private static FactState Forget(FactState state, Value owner)
    {
        var members = state.Bindings.Order.Where(holder => holder is MemberHolder member && ReferenceEquals(member.Receiver, owner) && IsObjectState(holder)).ToList();
        return members.Count == 0 ? state : state with { Bindings = state.Bindings.Remove(members) };
    }

    private static FactState Release(FactState state, Value? owner)
    {
        return owner is null || !state.Controlled.Contains(owner) ? state : Forget(state, owner) with { Controlled = state.Controlled.Remove(owner) };
    }

    private static bool IsObjectState(object holder)
    {
        return holder is MemberHolder { Member: var member } && ObjectMembers.IsOwnState(member);
    }

    private Value? Controlled(FactState state, LocalVariable local, Term? term)
    {
        return Named(term) is { } value && state.Controlled.Contains(value) && holders.Objects.Holds(local) ? value : null;
    }

    public ImmutableDictionary<LocalVariable, Value> Lending(FactState state, object closure)
    {
        return holders.Objects.LentTo(closure).Select(local => (Local: local, Value: state.Bindings.Get(local)))
            .Where(lent => lent.Value is { } value && state.Controlled.Contains(value))
            .ToImmutableDictionary(lent => lent.Local, lent => lent.Value!);
    }

    public ImmutableDictionary<LocalVariable, Value> LendingUncalled(object closure)
    {
        return holders.Objects.LentTo(closure).ToImmutableDictionary(local => local, local => flowGraphs.FactValues.Create(local.Type, local.Name, local.DeclarationNode!));
    }

    // Two names the callers always give one object share it inside as well, so a guard through either proves both.
    public FactState Lent(FactState entry, IReadOnlyList<ImmutableDictionary<LocalVariable, Value>> calls)
    {
        var given = new List<(LocalVariable Local, Value Value)>();
        foreach(var local in calls[0].Keys.Where(local => calls.All(call => call.ContainsKey(local))))
        {
            var same = given.Find(other => calls.All(call => ReferenceEquals(call[local], call[other.Local])));
            var value = same.Value ?? reading.Fresh(ref entry, local.Type, local.Name, calls[0][local].Node);
            given.Add((local, value));
            entry = entry with { Bindings = entry.Bindings.Set(local, value), Controlled = entry.Controlled.Add(value) };
        }

        return entry;
    }

    // Two paths that leave one local naming different objects leave it naming neither, so a write through it would go unseen.
    private static FactState JoinControlled(FactState joined, FactState left, FactState right)
    {
        var controlled = left.Controlled.Intersect(right.Controlled);
        if(controlled.IsEmpty)
        {
            return joined;
        }

        foreach(var local in left.Bindings.Order.Concat(right.Bindings.Order).OfType<LocalVariable>())
        {
            var (mine, theirs) = (left.Bindings.Get(local), right.Bindings.Get(local));
            if(!ReferenceEquals(mine, theirs))
            {
                controlled = controlled.Except(new[] { mine, theirs }.OfType<Value>());
            }
        }

        var lost = joined.Bindings.Order.Where(holder => holder is MemberHolder { Receiver: var owner } && IsObjectState(holder)
            && Requirement.Unrefined(owner.Type) is not StructType && !controlled.Contains(owner)).ToList();
        return joined with { Controlled = controlled, Bindings = lost.Count == 0 ? joined.Bindings : joined.Bindings.Remove(lost) };
    }

    private static (FactState Joined, FactState Source) WidenObjects(FactState joined, FactState source)
    {
        var changed = joined.Bindings.Order.Concat(source.Bindings.Order).Distinct()
            .Where(holder => IsObjectState(holder) && !ReferenceEquals(joined.Bindings.Get(holder), source.Bindings.Get(holder))).ToList();
        return changed.Count == 0 ? (joined, source)
            : (joined with { Bindings = joined.Bindings.Remove(changed) }, source with { Bindings = source.Bindings.Remove(changed) });
    }
}