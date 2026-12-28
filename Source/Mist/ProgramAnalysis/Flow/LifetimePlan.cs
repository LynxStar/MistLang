using System.Collections.Immutable;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.ProgramAnalysis.Flow;

internal enum LifetimeRelease
{
    None,
    AtExit,
    Guarded,
}

internal enum SelectedRelease
{
    None,
    Always,
    Conditional,
}

internal readonly record struct LifetimeMark(object Owner, bool Owned, InvocationExpression? Gate = null, bool AtArgument = false,
    ArgumentChoice? Choice = null);

/// <summary>
/// A mark sits on the expression, not its statement, because a throw on either side of a hand-off made
/// mid-expression must see who owns the value. An argument mark applies after the argument's conversion
/// or location evaluation, including when the emitter prepares that operand before writing the call.
/// </summary>
internal sealed partial class LifetimePlan(FlowGraphs? flowGraphs, IReadOnlyDictionary<LocalVariable, LocalDeclarationStatement> declarations)
{
    public static readonly LifetimePlan Empty = new(null, ImmutableDictionary<LocalVariable, LocalDeclarationStatement>.Empty);

    private readonly HashSet<object> covered = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<object> automatic = new(flowGraphs is null ? [] : declarations.Keys.Where(local => LocalLifetimes.IsTracked(flowGraphs, local.Type)), ReferenceEqualityComparer.Instance);
    private readonly HashSet<object> followed = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<object, HeldTask> tasks = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<object> handedOn = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<object> owed = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<object> reached = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<object, Holding> entries = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<object> changing = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Expression, List<LifetimeMark>> marks = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<object, SyntaxNode> acquisitions = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<WithBlockStatement, (object Owner, Holding Holding)> scoped = new(ReferenceEqualityComparer.Instance);

    private readonly HashSet<Expression> discarded = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<Expression> heldOperands = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<Expression> selectedEnds = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<Expression> repeatedIndexes = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<Expression> repeatedOperands = new(ReferenceEqualityComparer.Instance);

    private void RequireWritable()
    {
        if(ReferenceEquals(this, Empty))
        {
            throw new InvalidOperationException("The empty lifetime plan cannot be modified.");
        }
    }

    public IEnumerable<Expression> Discarded => discarded.Concat(selectedEnds);

    public bool EndsAtStatement(Expression expression)
    {
        return discarded.Contains(expression);
    }

    public SelectedRelease ReleaseOfSelection(Expression expression)
    {
        if(selectedEnds.Count == 0)
        {
            return SelectedRelease.None;
        }

        var leaves = Operands.Selected(expression);
        if(!leaves.Any(selectedEnds.Contains))
        {
            return SelectedRelease.None;
        }

        return leaves.All(selectedEnds.Contains) ? SelectedRelease.Always : SelectedRelease.Conditional;
    }

    public bool IsRepeated(IndexExpression index)
    {
        return repeatedIndexes.Contains(index);
    }

    internal void RepeatAt(FlowGraphs flowGraphs, object node)
    {
        RequireWritable();
        if(IndexHandoffs.Repeated(flowGraphs, node) is { } index)
        {
            _ = repeatedIndexes.Add(index);
            repeatedOperands.UnionWith(HeldOperands.Of(flowGraphs, node));
        }
    }

    public bool HoldsForAccessors(Expression operand)
    {
        return repeatedOperands.Contains(operand);
    }

    internal void DiscardAt(FlowGraphs flowGraphs, object site)
    {
        RequireWritable();
        End(EndedValues.EndingAt(flowGraphs, site));
    }

    internal void DiscardValue(FlowGraphs flowGraphs, Expression expression, bool scopeless)
    {
        RequireWritable();
        End(EndedValues.Ending(flowGraphs, expression, scopeless));
    }

    private void End(IEnumerable<DiscardedEnd> endings)
    {
        foreach(var ending in endings)
        {
            if(ending.WhenSelected)
            {
                EndWhenSelected(ending.Value);
            }
            else
            {
                EndAtStatement(ending.Value);
            }
        }
    }

    internal void EndWhenSelected(Expression expression)
    {
        RequireWritable();
        _ = selectedEnds.Add(expression);
    }

    internal void EndAtStatement(Expression expression)
    {
        RequireWritable();
        _ = discarded.Add(expression);
    }

    public RefLocalScopes RefScopes { get; init; } = RefLocalScopes.Empty;

    public Lazy<IReadOnlySet<Expression>> StoredSlots { get; init; } = new(ImmutableHashSet<Expression>.Empty);

    public LocalTiers Tiers { get; init; } = LocalTiers.Declared;

    public bool Covers(LocalDeclarationStatement declaration)
    {
        return declarations.TryGetValue(declaration.Local, out var covering) && ReferenceEquals(covering, declaration);
    }

    public bool Covers(object owner)
    {
        return covered.Contains(owner) || (owner is LocalVariable local && declarations.ContainsKey(local));
    }

    public LifetimeRelease ReleaseOf(LocalDeclarationStatement declaration)
    {
        return Covers(declaration) ? ReleaseOf(declaration.Local) : LifetimeRelease.None;
    }

    public LifetimeRelease ReleaseOf(object owner)
    {
        if(!Covers(owner) || !automatic.Contains(owner) || !owed.Contains(owner))
        {
            return LifetimeRelease.None;
        }

        return changing.Contains(owner) ? LifetimeRelease.Guarded : LifetimeRelease.AtExit;
    }

    /// <summary>
    /// What is left of a release a whole-body approximation decided: a path that handed a followed parameter on does
    /// not release it.
    /// </summary>
    public LifetimeRelease Narrowed(object owner, LifetimeRelease approximated)
    {
        return approximated is not LifetimeRelease.AtExit || !Follows(owner) ? approximated
            : !owed.Contains(owner) ? LifetimeRelease.None
            : changing.Contains(owner) ? LifetimeRelease.Guarded : LifetimeRelease.AtExit;
    }

    /// <summary>
    /// Whether the statement still ends a Result's success payload after <paramref name="read"/>. The failure return hands
    /// the carrier on as well, but only the error it holds then.
    /// </summary>
    public bool EndsPayload(Expression read, Expression carrier)
    {
        if(ReleaseOf(carrier) is LifetimeRelease.None)
        {
            return false;
        }

        var failing = read is ResultPropagationExpression propagation
            ? BodyWalker.DescendantsAndSelf(propagation.FailureReturn).ToHashSet(ReferenceEqualityComparer.Instance) : [];
        return !marks.Any(found => !failing.Contains(found.Key)
            && found.Value.Exists(mark => ReferenceEquals(mark.Owner, carrier) && !mark.Owned));
    }

    public bool Follows(object owner)
    {
        return followed.Contains(owner);
    }

    internal void Follow(object owner)
    {
        RequireWritable();
        _ = followed.Add(owner);
    }

    public HeldTask? TaskOf(object owner)
    {
        return tasks.TryGetValue(owner, out var held) ? held : null;
    }

    /// <summary>
    /// Whether a call may have handed on the task <paramref name="owner"/> holds, which only its record says (<see cref="TaskHandovers"/>).
    /// </summary>
    public bool MayHandOn(object owner)
    {
        return handedOn.Contains(owner);
    }

    internal void HandOn(object owner)
    {
        RequireWritable();
        _ = handedOn.Add(owner);
    }

    internal void HoldTask(object owner, HeldTask held)
    {
        RequireWritable();
        tasks[owner] = held;
        if(owner is Parameter parameter)
        {
            Enter(owner, TaskHolders.EntryOf(parameter.Type));
        }
    }

    public bool HoldsOperand(Expression operand)
    {
        return heldOperands.Contains(operand) && ReleaseOf(operand) is not LifetimeRelease.None;
    }

    internal void HoldOperand(Expression operand)
    {
        RequireWritable();
        _ = heldOperands.Add(operand);
    }

    public bool NeedsFlag(object owner)
    {
        return replacementFlags.Contains(owner) || ReleaseOf(owner) is LifetimeRelease.Guarded
            || Narrowed(owner, LifetimeRelease.AtExit) is LifetimeRelease.Guarded
            || scoped.Values.Any(scope => ReferenceEquals(scope.Owner, owner)
                && (scope.Holding == (Holding.Owned | Holding.Unowned) || (changing.Contains(owner) && owed.Contains(owner))));
    }

    public (object Owner, LifetimeRelease Release)? ReleaseAt(WithBlockStatement scope)
    {
        if(!scoped.TryGetValue(scope, out var found))
        {
            return null;
        }

        var release = found.Holding switch
        {
            Holding.Owned => LifetimeRelease.AtExit,
            Holding.Owned | Holding.Unowned => LifetimeRelease.Guarded,
            _ => LifetimeRelease.None,
        };

        return (found.Owner, release);
    }

    public IReadOnlyList<LifetimeMark> MarksAfter(Expression node, bool atArgument = false)
    {
        return marks.TryGetValue(node, out var found)
            ? found.Where(mark => mark.AtArgument == atArgument && NeedsFlag(mark.Owner)).ToList()
            : [];
    }

    internal void Restate(Expression written, Expression restated)
    {
        if(marks.TryGetValue(written, out var found))
        {
            marks[restated] = found;
        }
    }

    public bool Gates(InvocationExpression call)
    {
        return marks.Values.Any(found => found.Exists(mark => ReferenceEquals(mark.Gate, call) && NeedsFlag(mark.Owner)));
    }

    public SyntaxNode? AcquiredAt(LocalDeclarationStatement declaration)
    {
        return declaration.Initializer?.Node ?? acquisitions.GetValueOrDefault(declaration.Local) ?? (TaskOf(declaration.Local) is null ? null : declaration.Local.DeclarationNode);
    }

    internal void Cover(object owner, bool automaticallyDrops = true)
    {
        RequireWritable();
        _ = covered.Add(owner);

        if(automaticallyDrops)
        {
            _ = automatic.Add(owner);
        }
    }

    public Holding EntryOf(object owner)
    {
        return entries.GetValueOrDefault(owner, Holding.Owned);
    }

    internal void Enter(object owner, Holding holding)
    {
        RequireWritable();
        entries[owner] = holding;
        if(holding != Holding.Owned)
        {
            _ = changing.Add(owner);
        }
    }

    /// <summary>
    /// Whether some path runs the release <see cref="ReleaseOf(object)"/> writes. The release guards every step the lowering
    /// treats as able to throw, so one that guards only steps that cannot is written and never runs.
    /// </summary>
    public bool Reaches(object owner)
    {
        return reached.Contains(owner);
    }

    internal void Owe(object owner, bool isReached = true)
    {
        RequireWritable();
        _ = owed.Add(owner);
        if(isReached)
        {
            _ = reached.Add(owner);
        }
    }

    internal void MarkTupleSelection(FlowGraphs flowGraphs, LocalVariable target, Expression element)
    {
        RequireWritable();
        // A mixed selection leaves named owners untouched, even when the new local outlives the selection.
        var leaves = HandoffValues.Elements(flowGraphs, element).ToList();
        if(leaves.Exists(leaf => !HeldOperands.IsFreshElement(flowGraphs, leaf)))
        {
            foreach(var leaf in leaves)
            {
                Mark(leaf, target, HeldOperands.IsFreshElement(flowGraphs, leaf));
            }
        }
    }

    internal void Mark(Expression at, object owner, bool owned, InvocationExpression? gate = null, bool atArgument = false,
        ArgumentChoice? choice = null)
    {
        RequireWritable();
        _ = changing.Add(owner);

        if(!marks.TryGetValue(at, out var found))
        {
            found = [];
            marks.Add(at, found);
        }

        var mark = new LifetimeMark(owner, owned, gate, atArgument, choice);
        if(!found.Contains(mark))
        {
            found.Add(mark);
        }

        if(owned)
        {
            _ = acquisitions.TryAdd(owner, at.Node);
        }
    }

    internal void Scope(WithBlockStatement scope, object owner, Holding holding)
    {
        RequireWritable();
        scoped[scope] = (owner, scoped.TryGetValue(scope, out var found) ? found.Holding | holding : holding);

        if(holding.HasFlag(Holding.Owned))
        {
            _ = changing.Add(owner);
        }
    }

    internal void Settle()
    {
        foreach(var (_, (owner, holding)) in scoped)
        {
            if(holding == (Holding.Owned | Holding.Unowned))
            {
                Owe(owner);
            }
        }
    }
}