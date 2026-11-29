using System.Collections.Immutable;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// Ownership-v3 Requirement 12.2: what a producer lends stays lent while its task is pending. The loans are recorded at the
/// producer under the task's <see cref="TaskHomes"/> home and judged like a lease's, kept apart from
/// <see cref="State.Leases"/> so that nothing ending a lease ends them. They follow the task from holder to holder, swap with
/// it, and are released where it completes: at its await, when its holder is overwritten or leaves scope, or at the end of
/// the block that awaits a discarded task. When the lender leaves scope first the task is completed there, which a linear
/// task cannot survive (<see cref="ProgramAnalysisDiagnostics.LinearTaskOutlivesLender"/>). A task still holding loans that
/// goes anywhere the body cannot follow is <see cref="ProgramAnalysisDiagnostics.PendingTaskEscapes"/>, and that use
/// releases its loans, so a later use of the lender is not a second report of the same mistake.
/// </summary>
internal sealed partial class OwnershipFlow
{
    private Dictionary<LocalVariable, WithBlockStatement>? withsOf;

    private static IEnumerable<Loan> AllLoans(State state)
    {
        return state.Leases.Values.Concat(state.Awaiting.Values).SelectMany(loans => loans);
    }

    private static IEnumerable<Loan> LoansOutside(State state, ImmutableHashSet<LocalVariable> via)
    {
        return state.Leases.Where(pair => !via.Contains(pair.Key)).SelectMany(pair => pair.Value).Concat(state.Awaiting.Values.SelectMany(loans => loans));
    }

    private static ImmutableDictionary<object, ImmutableHashSet<Loan>> JoinAwaiting(
        ImmutableDictionary<object, ImmutableHashSet<Loan>> left, ImmutableDictionary<object, ImmutableHashSet<Loan>> right)
    {
        foreach(var (home, loans) in right)
        {
            left = left.SetItem(home, left.TryGetValue(home, out var prior) ? prior.Union(loans) : loans);
        }

        return left;
    }

    private static bool SameAwaiting(ImmutableDictionary<object, ImmutableHashSet<Loan>> left, ImmutableDictionary<object, ImmutableHashSet<Loan>> right)
    {
        return left.Count == right.Count && left.All(pair => right.TryGetValue(pair.Key, out var found) && pair.Value.SetEquals(found));
    }

    private State Awaited(State state, FlowStep step)
    {
        return step switch
        {
            { Kind: FlowStepKind.Evaluate, Node: Expression produced } when Producers.Is(produced) => Followed(state, produced, Lent(state, produced)),
            { Kind: FlowStepKind.Evaluate, Node: LocalReferenceExpression read } when Moving(state, read) is { } loans
                && Home(read) is { Kind: not TaskHomeKind.Escapes } home && !ReferenceEquals(home.Holder, read.Local) => Followed(Without(state, Holding(state, read.Local)), read, loans),
            { Kind: FlowStepKind.Evaluate, Node: LocalReferenceExpression read } when Moving(state, read) is not null && Home(read) is { Kind: TaskHomeKind.Escapes } => Without(state, Holding(state, read.Local)),
            { Kind: FlowStepKind.Evaluate, Node: InvocationExpression awaited } when state.Awaiting.ContainsKey(awaited) => state with { Awaiting = state.Awaiting.Remove(awaited) },
            { Kind: FlowStepKind.Declare, Node: LocalDeclarationStatement declaration } => Rehomed(state, declaration, declaration.Local),
            { Kind: FlowStepKind.Bind, Node: var pattern, Variable: { } bound } => Rehomed(state, pattern, bound),
            { Kind: FlowStepKind.Introduce, Node: TupleDeconstructionStatement split, Variable: { } target } => Rehomed(state, new TaskSplit(split, IndexOf(split, target)), target),
            { Kind: FlowStepKind.Evaluate, Node: AssignmentExpression { Target: LocalReferenceExpression { Local: var written } } assignment }
                when TaskResult.Awaits(written.Type) => Rehomed(state, assignment, written),
            { Kind: FlowStepKind.Evaluate, Node: SwapExpression { Left: LocalReferenceExpression left, Right: LocalReferenceExpression right } } => Swapped(state, left.Local, right.Local),
            { Kind: FlowStepKind.Leave, Node: Block block } => Left(state, block),
            _ => state,
        };
    }

    private ImmutableHashSet<Loan> Lent(State state, Expression producer)
    {
        var loans = ImmutableHashSet<Loan>.Empty;

        foreach(var (operand, kind) in PendingLoans.Operands(producer, tiers, self?.Type, parents))
        {
            var places = operand is null ? self is null ? [] : [Place.Of(self)] : MovedSources(operand);

            foreach(var place in places.SelectMany(place => Rooted(state, place)).Where(Stateful).Where(place => !CapturedLender(place.Root)).Distinct())
            {
                loans = loans.Union(ValuesOf(state.Values, place).Select(value => new Loan(place, kind, value) { Pending = true, Reading = FlowGraphs.Shared.Reads.ReadOf(operand) }));
            }
        }

        return loans;
    }

    private bool CapturedLender(LocalVariable root)
    {
        return own is not null && !own.Contains(root) && !IsSelf(root) && EscapeAnalyzer.Refused(root, every: false);
    }

    private bool Mistyped(Expression task, TaskHome home)
    {
        return home.At is MemberAccessExpression { IsFailed: true } || (home.At is { } taker && ValueTargets.Of(taker, context.Model.TypeInterner)
            .Any(target => target.Value is { } value && BodyWalker.DescendantsAndSelf(value).Contains(task) && Assignability.Judge(value, target.To, context.Model.TypeInterner) is not null));
    }

    private ImmutableHashSet<Loan>? Moving(State state, LocalReferenceExpression read)
    {
        return state.Awaiting.TryGetValue(Holding(state, read.Local), out var loans) && !loans.IsEmpty && !Exchanged(read) && !IsTarget(read) ? loans : null;
    }

    private LocalVariable Holding(State state, LocalVariable local)
    {
        var seen = new HashSet<LocalVariable>(ReferenceEqualityComparer.Instance);

        while(!state.Awaiting.ContainsKey(local) && seen.Add(local) && SiteOf(local) is { Moves: false, Nested: false, Scrutinee: var tested }
            && OwnershipAnalyzer.Unwrapped(tested) is LocalReferenceExpression { Local: { IsRef: false } holder })
        {
            local = holder;
        }

        return local;
    }

    /// <summary>
    /// What a loan taken through <paramref name="place"/> is a loan of. The recipient of a lease (a pattern variable, a declared
    /// or inferred lease, a copy of one, a <c>ref</c> local, a <c>with</c> binding) stands for what it leases, so the loan is of
    /// its lender at the same field path, followed until a place that leases nothing (ownership-v3 Requirements 10.1 and 12.2).
    /// A pattern variable that tests a task without taking it leaves the task with the local it tests (<see cref="TaskHomes"/>),
    /// so the narrowed variable is that local's task wherever it is read (<see cref="Holding"/>).
    /// </summary>
    private IEnumerable<Place> Rooted(State state, Place place)
    {
        var seen = new HashSet<LocalVariable>(ReferenceEqualityComparer.Instance);
        var pending = new Stack<Place>([place]);

        while(pending.TryPop(out var current))
        {
            var lenders = IsSelf(current.Root) || !seen.Add(current.Root) ? []
                : state.Leases.TryGetValue(current.Root, out var loans) ? loans.Select(loan => loan.Lender).Distinct().ToList()
                : WithOf(current.Root) is { } scope && !Takes(scope, current.Root) ? MovedSources(scope.Value).Where(Stateful).ToList()
                : [];
            _ = lenders.RemoveAll(lender => ReferenceEquals(lender.Root, current.Root));

            if(lenders.Count == 0)
            {
                yield return current;
                continue;
            }

            foreach(var lender in lenders)
            {
                pending.Push(current.Path.Aggregate(lender, (holder, field) => holder.Child(field)));
            }
        }
    }

    private WithBlockStatement? WithOf(LocalVariable binding)
    {
        withsOf ??= parents.Keys.Concat(parents.Values).OfType<WithBlockStatement>().Where(scope => scope.Binding is not null)
            .DistinctBy(scope => scope.Binding).ToDictionary(scope => scope.Binding!, scope => scope, (IEqualityComparer<LocalVariable>)ReferenceEqualityComparer.Instance);
        return withsOf.GetValueOrDefault(binding);
    }

    private bool Exchanged(Expression read)
    {
        return parents.TryGetValue(read, out var parent) && parent is SwapExpression;
    }

    private bool IsTarget(Expression read)
    {
        return parents.TryGetValue(read, out var parent) && parent is AssignmentExpression assignment && ReferenceEquals(assignment.Target, read);
    }

    private State Followed(State state, Expression task, ImmutableHashSet<Loan> loans)
    {
        if(loans.IsEmpty || Home(task) is not { Kind: not TaskHomeKind.Escapes } home || (home.Kind == TaskHomeKind.Now && ReferenceEquals(home.At, task)))
        {
            return state;
        }

        var key = home.At!;
        return state with { Awaiting = state.Awaiting.SetItem(key, state.Awaiting.TryGetValue(key, out var prior) ? prior.Union(loans) : loans) };
    }

    private TaskHome Home(Expression task)
    {
        var home = TaskHomes.Of(task, parents);
        return home is { Kind: TaskHomeKind.Holder, Holder: { } holder } && own is not null && !own.Contains(holder) ? home with { Kind = TaskHomeKind.Escapes } : home;
    }

    private static State Without(State state, LocalVariable holder)
    {
        return state with { Awaiting = state.Awaiting.Remove(holder) };
    }

    private static State Rehomed(State state, object binding, LocalVariable holder)
    {
        var awaiting = state.Awaiting.Remove(holder);
        return state with { Awaiting = awaiting.TryGetValue(binding, out var loans) ? awaiting.Remove(binding).SetItem(holder, loans) : awaiting };
    }

    private static State Swapped(State state, LocalVariable left, LocalVariable right)
    {
        var awaiting = state.Awaiting.Remove(left).Remove(right);

        if(state.Awaiting.TryGetValue(left, out var leftLoans))
        {
            awaiting = awaiting.SetItem(right, leftLoans);
        }

        if(state.Awaiting.TryGetValue(right, out var rightLoans))
        {
            awaiting = awaiting.SetItem(left, rightLoans);
        }

        return state with { Awaiting = awaiting };
    }

    private State Left(State state, Block block)
    {
        var awaiting = state.Awaiting.Remove(block);

        foreach(var (home, loans) in awaiting)
        {
            if(home is LocalVariable holder && DeclaredIn(holder, block))
            {
                awaiting = awaiting.Remove(home);
            }
            else if(loans.Where(loan => DeclaredIn(loan.Lender.Root, block)).ToImmutableHashSet() is { IsEmpty: false } ended)
            {
                awaiting = awaiting.SetItem(home, loans.Except(ended));
            }
        }

        return state with { Awaiting = awaiting };
    }

    private bool DeclaredIn(LocalVariable local, Block block)
    {
        return declaringBlocks.TryGetValue(local, out var home) && ReferenceEquals(home, block);
    }

    private void JudgeTasks(State state, FlowStep step)
    {
        switch(step)
        {
            case { Kind: FlowStepKind.Evaluate, Node: Expression produced } when Producers.Is(produced) && Home(produced) is { Kind: TaskHomeKind.Escapes } home
                && Lent(state, produced).FirstOrDefault() is { } loan:
                Escaped(produced, home, $"the task of '{Named(produced)}'", loan);
                break;

            case { Kind: FlowStepKind.Evaluate, Node: LocalReferenceExpression read } when Moving(state, read) is { } loans && Home(read) is { Kind: TaskHomeKind.Escapes } home:
                Escaped(read, home, $"task '{read.Local.Name}'", loans.First());
                break;

            case { Kind: FlowStepKind.Evaluate, Node: AssignmentExpression { Target: LocalReferenceExpression { Local: var written } target } }
                when own is not null && !own.Contains(written) && state.Awaiting.TryGetValue(written, out var held) && !held.IsEmpty:
                context.Report(ProgramAnalysisDiagnostics.PendingTaskEscapes, target.Node, [target], new EnumValue("replace"),
                    new NameValue($"task '{written.Name}' inside a closure"), new NameValue(held.First().Lender.Display), Reading(state, held.First().Lender, target));
                break;

            case { Kind: FlowStepKind.Leave, Node: Block block }:
                foreach(var (home, loans) in state.Awaiting)
                {
                    if(home is LocalVariable holder && !DeclaredIn(holder, block) && TaskHomes.IsLinear(holder.Type)
                        && loans.FirstOrDefault(loan => DeclaredIn(loan.Lender.Root, block)) is { } ended && holder.DeclarationNode is { } at)
                    {
                        context.Report(ProgramAnalysisDiagnostics.LinearTaskOutlivesLender, at, [], new NameValue(holder.Name), new NameValue(ended.Lender.Display));
                    }
                }

                break;
        }
    }

    private void Escaped(Expression task, TaskHome home, string described, Loan loan)
    {
        if(Mistyped(task, home))
        {
            return;
        }

        var action = home.At switch
        {
            ReturnStatement => "return",
            InvocationExpression or NewExpression or ObjectInitializerAssignment => "pass",
            LambdaExpression or AsyncBlockExpression => "return",
            null => "keep",
            _ => "store",
        };

        context.Report(ProgramAnalysisDiagnostics.PendingTaskEscapes, task.Node, [task], new EnumValue(action), new NameValue(described), new NameValue(loan.Lender.Display),
            Reading(loan.Reading));
    }

    private static string Named(Expression producer)
    {
        return producer switch
        {
            InvocationExpression { Method: { } method } => method.Name,
            AsyncBlockExpression => "async block",
            _ => "async",
        };
    }
}