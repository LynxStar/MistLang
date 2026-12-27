using System.Collections.Immutable;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// Which stack-only values a suspension makes unusable. C# treats every local as unassigned once an await
/// resumes and refuses a ref struct read before its next assignment, field by field, so a value that is
/// assigned again or never read again is no conflict.
/// </summary>
internal sealed class StackSuspensionFlow(
    IReadOnlyList<LocalVariable> locals, LocalAssignmentSlots slots, Func<FlowStep, bool> awaits, IReadOnlyDictionary<object, object> deferred,
    Expression? result = null)
    : IFlowLattice<StackSuspensionFlow.State>
{
    private static readonly ImmutableHashSet<object> Nothing = ImmutableHashSet.Create<object>(ReferenceEqualityComparer.Instance);

    private readonly Dictionary<object, List<Expression>> temporaries = new(ReferenceEqualityComparer.Instance);

    private readonly object[] all = [.. slots.All, .. locals.Where(local => slots.Required(new LocalStoragePath(local)).Count == 0)];

    public static State Entry => new(Nothing, Nothing, Nothing);

    public State Join(State left, State right)
    {
        return new State(left.Lost.Union(right.Lost), left.Held.Union(right.Held), left.Pending.Union(right.Pending));
    }

    public bool Same(State left, State right)
    {
        return left.Lost.SetEquals(right.Lost) && left.Held.SetEquals(right.Held) && left.Pending.SetEquals(right.Pending);
    }

    public State Transfer(State state, FlowStep step)
    {
        if(awaits(step) || Completing(state, step).Any())
        {
            state = state with { Lost = state.Lost.Union(all).Union(state.Held) };
        }

        if(step.Kind == FlowStepKind.Leave)
        {
            return state with { Pending = state.Pending.Except(Completing(state, step)) };
        }

        if(step.Kind is FlowStepKind.Declare or FlowStepKind.Introduce or FlowStepKind.End && deferred.ContainsKey(step.Node))
        {
            state = state with { Pending = state.Pending.Add(step.Node) };
        }

        if(Holds(step))
        {
            state = state with { Held = state.Held.Add(step.Node), Lost = state.Lost.Remove(step.Node) };
        }

        var written = Written(step).ToList();
        if(Ending(step) is { Count: > 0 } ended)
        {
            state = state with { Held = state.Held.Except(ended), Lost = state.Lost.Except(ended) };
        }

        return state with
        {
            Lost = state.Lost.Except(written.SelectMany(slots.Written)).Except(written.Where(path => path.Receiver is null).Select(path => path.Local)),
        };
    }

    public IEnumerable<object> Completing(State state, FlowStep step)
    {
        return step.Kind == FlowStepKind.Leave
            ? state.Pending.Where(task => ReferenceEquals(deferred[task], step.Node))
            : [];
    }

    public bool IsLost(State state, LocalStoragePath path)
    {
        return slots.Tracks(path) && (state.Lost.Contains(path.Local) || slots.Required(path).Any(state.Lost.Contains));
    }

    public IEnumerable<Expression> LostReads(State state, FlowStep step)
    {
        if(step.Kind != FlowStepKind.Evaluate || step.IsStorageReceiver)
        {
            return [];
        }

        IEnumerable<object> read = step.Node is CompoundAssignmentExpression compound ? [compound.Target] : [step.Node, .. Exchanges.Written(step.Node)];
        return read.OfType<Expression>().Where(expression => LocalStoragePath.Of(expression) is { } path && IsLost(state, path));
    }

    public static IEnumerable<Expression> LostOperands(State state, FlowStep step)
    {
        return step switch
        {
            { Kind: FlowStepKind.Introduce, Node: ForEachStatement loop } => Iterates(loop) && state.Lost.Contains(loop) ? [loop.Collection] : [],
            { Kind: FlowStepKind.End, Node: ForEachStatement loop } => state.Lost.Contains(loop) && Disposes(loop) ? [loop.Collection] : [],
            _ => Operands(step).Where(state.Lost.Contains),
        };
    }

    private static bool Disposes(ForEachStatement loop)
    {
        return Iterates(loop) && loop.GetEnumerator is { ReturnType: var enumerator } && (ClrCallbacks.Implements(enumerator, "System.IDisposable")
            || (ClrCallbacks.Answering(enumerator, "Dispose", 0) is { Modifiers.Accessibility: not Accessibility.Private } dispose && OptionalUnion.IsVoid(dispose.ReturnType)));
    }

    /// <summary>
    /// The temporaries that must end where their full expression does (ownership-v3 Glossary, Place) with an await in between.
    /// </summary>
    public IEnumerable<Expression> LostTemporaries(State state, FlowStep step)
    {
        return Ending(step).Where(value => state.Lost.Contains(value) || (state.Held.Contains(value) && awaits(step)));
    }

    private List<Expression> Ending(FlowStep step)
    {
        var root = step switch
        {
            { Kind: FlowStepKind.End, Node: ExpressionStatement statement } => statement.Expression,
            { Kind: FlowStepKind.End, Node: Expression clause } => clause,
            { Kind: FlowStepKind.Declare, Node: LocalDeclarationStatement declaration } => declaration.Initializer,
            { Kind: FlowStepKind.Introduce, Node: TupleDeconstructionStatement deconstruction } => deconstruction.Initializer,
            { Kind: FlowStepKind.Evaluate, Node: ReturnStatement returned } => returned.Value,
            { Kind: FlowStepKind.Run, Node: ForEachStatement loop } => loop.Collection,
            { Kind: FlowStepKind.Run, Node: WithBlockStatement scope } => scope.Value,
            { Kind: FlowStepKind.Evaluate } when ReferenceEquals(step.Node, result) => result,
            _ => null,
        };
        if(root is null)
        {
            return [];
        }

        if(!temporaries.TryGetValue(root, out var ending))
        {
            var held = step.Node is LocalDeclarationStatement ? LentValues.Initializing(EmissionFlow.Graphs, root) : LentValues.Within(EmissionFlow.Graphs, root);
            var scoped = ReferenceEquals(root, step.Node) || ReferenceEquals(root, result) ? FreshReceivers.Within(EmissionFlow.Graphs, root) : [];
            temporaries[root] = ending = [.. held.Concat(scoped).Where(value => RefStructs.Is(value.Type))];
        }

        return ending;
    }

    private static bool Holds(FlowStep step)
    {
        return step switch
        {
            { Kind: FlowStepKind.Evaluate, Node: Expression expression } => RefStructs.Is(expression.Type),
            { Kind: FlowStepKind.Run, Node: ForEachStatement } => true,
            _ => false,
        };
    }

    private static IEnumerable<Expression> Operands(FlowStep step)
    {
        return step switch
        {
            { Kind: FlowStepKind.Run, Node: NewExpression creation } => creation.Arguments,
            { Kind: FlowStepKind.Evaluate, Node: NewExpression { Initializer.Count: 0 } creation } => creation.Arguments,
            { Kind: FlowStepKind.Evaluate, Node: InvocationExpression call }
                => ProgramAnalysis.Operands.ReceiverOf(call) is { } receiver ? [receiver, .. call.Arguments] : call.Arguments,
            { Kind: FlowStepKind.Evaluate, Node: BinaryExpression binary } => [binary.Left, binary.Right],
            { Kind: FlowStepKind.Evaluate, Node: IndexExpression index } => [index.Receiver],
            { Kind: FlowStepKind.Evaluate, Node: AssignmentExpression assignment } => TargetOperands(assignment.Target),
            { Kind: FlowStepKind.Evaluate, Node: CompoundAssignmentExpression compound } => TargetOperands(compound.Target),
            { Kind: FlowStepKind.Evaluate } => Exchanges.Written(step.Node).SelectMany(TargetOperands),
            _ => [],
        };
    }

    private static IEnumerable<Expression> TargetOperands(Expression target)
    {
        return target switch
        {
            IndexExpression index => [index.Receiver],
            MemberAccessExpression access => [access.Receiver],
            ExtensionPropertyAccessExpression extension => [extension.Receiver],
            TupleLiteralExpression tuple => tuple.Elements.SelectMany(TargetOperands),
            _ => [],
        };
    }

    public static bool Iterates(ForEachStatement loop)
    {
        return RefStructs.Is(loop.GetEnumerator?.ReturnType ?? loop.Collection.Type);
    }

    private static IEnumerable<LocalStoragePath> Written(FlowStep step)
    {
        var targets = step switch
        {
            { Kind: FlowStepKind.Declare or FlowStepKind.Introduce or FlowStepKind.Bind } => [],
            { Kind: FlowStepKind.Evaluate, Node: AssignmentExpression assignment } => Targets(assignment.Target),
            { Kind: FlowStepKind.Evaluate, Node: CompoundAssignmentExpression compound } => Targets(compound.Target),
            { Kind: FlowStepKind.Evaluate } => Exchanges.Written(step.Node),
            _ => [],
        };
        var paths = targets.Select(LocalStoragePath.Of).OfType<LocalStoragePath>();
        return step is { Kind: FlowStepKind.Declare or FlowStepKind.Introduce or FlowStepKind.Bind, Variable: { } declared }
            ? paths.Append(new LocalStoragePath(declared)) : paths;
    }

    private static IEnumerable<Expression> Targets(Expression target)
    {
        return target is TupleLiteralExpression tuple ? tuple.Elements.SelectMany(Targets) : [target];
    }

    public readonly record struct State(ImmutableHashSet<object> Lost, ImmutableHashSet<object> Held, ImmutableHashSet<object> Pending);
}