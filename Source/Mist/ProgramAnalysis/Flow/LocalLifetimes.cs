using System.Collections.Immutable;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Holdings = System.Collections.Immutable.ImmutableDictionary<object, Mist.ProgramAnalysis.Flow.Holding>;

namespace Mist.ProgramAnalysis.Flow;

[Flags]
internal enum Holding
{
    Owned = 1,
    Unowned = 2,
}

/// <summary>
/// A callee owns what it is given from the moment it is entered and releases it itself if it throws,
/// so the hand-offs of a call are made before its own throw is counted. A task keeps the subtree
/// approximation its promotion reads.
/// </summary>
internal sealed class LocalLifetimes : IFlowLattice<Holdings>
{
    private static readonly Holdings Nothing = ImmutableDictionary.Create<object, Holding>(ReferenceEqualityComparer.Instance);

    private readonly LifetimeOwners owners;
    private readonly HashSet<object> callees;
    private readonly Dictionary<object, List<(Statement Scope, Block Body)>> enclosing = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<Expression> partials = new(ReferenceEqualityComparer.Instance);
    private readonly ThisTiers tiers = new();
    private readonly IReadOnlySet<Expression> yielded;

    private LocalLifetimes(LifetimeOwners owners, object root)
    {
        this.owners = owners;
        yielded = owners.Taken.Count == 0 ? new HashSet<Expression>() : LentValues.Yielded(root, LocalOwnership.For(root), owners.Taken.ContainsKey);
        callees = BodyWalker.DescendantsAndSelf(root)
            .OfType<InvocationExpression>()
            .Select(invocation => invocation.Receiver)
            .Where(receiver => receiver is MemberAccessExpression { Member: null or MethodGroupResult })
            .ToHashSet<object>(ReferenceEqualityComparer.Instance);

        foreach(var (scope, body, _) in owners.Scopes)
        {
            Enclose(scope, body);
        }
    }

    public static bool IsTracked(IMistType type)
    {
        if(ResultTransfers.Payloads(type) is { Count: > 0 } payloads)
        {
            return payloads.Any(IsTracked);
        }

        if(UnionMembers.Of(type) is { } members)
        {
            return members.Any(IsTracked) || UnionMembers.Strictest(members
                .Where(member => !TaskResult.IsTask(member) && PurityJudge.Drops(member, awaitable: false).Any())
                .Select(ResultTransfers.Discipline)) is SubstructuralDiscipline.Linear;
        }

        return type is TypeParameter
            ? OwnedTypes.DisciplineOf(type) is SubstructuralDiscipline.Linear or SubstructuralDiscipline.Relevant
            : PurityJudge.DefinitionOf(type) is ConcreteType { Discipline: SubstructuralDiscipline.Linear }
                && !TaskResult.IsTask(type)
                && PurityJudge.Drops(type, awaitable: false).Any();
    }

    public static bool IsOwed(IMistType type)
    {
        return IsTracked(type) || (OwnedTypes.DisciplineOf(type) == SubstructuralDiscipline.Relevant && !TaskResult.Awaits(type)
            && ResultTypes.Of(type) is null && PurityJudge.Drops(type, awaitable: false).Any());
    }

    public static bool IsHeld(IMistType type)
    {
        return IsTracked(type) || TaskResult.Awaits(type);
    }

    public static bool IsScoped(IMistType type)
    {
        if(ResultTransfers.Payloads(type) is { Count: > 0 } payloads)
        {
            return !payloads.Any(IsTracked) && payloads.Any(IsScoped);
        }

        if(UnionMembers.Of(type) is { } members)
        {
            return !IsTracked(type) && members.Any(IsScoped);
        }

        return PurityJudge.DefinitionOf(type) is ConcreteType { Discipline: SubstructuralDiscipline.Affine }
            && PurityJudge.Drops(type, awaitable: false).Any();
    }

    public static LifetimePlan Plan(object root, Method? method = null, ConcreteType? holder = null, FlowGraph? graph = null)
    {
        var owners = LifetimeOwners.Of(root, method, holder);
        var overwrites = EndedValues.Overwrites(root, method);

        if(owners.Count == 0 && owners.Declarations.Count == 0)
        {
            return overwrites.Count > 0 || owners.Leases.Count > 0 || method is Constructor || BodyWalker.DescendantsAndSelf(root).OfType<WithBlockStatement>().Any()
                ? new LifetimePlan(owners.Declarations) { Ownership = LocalOwnership.For(root), Overwrites = overwrites, Member = method, Leases = owners.Leases }
                : LifetimePlan.Empty;
        }

        var plan = new LifetimePlan(owners.Declarations)
        {
            Ownership = LocalOwnership.For(root),
            Bound = owners.Bound,
            Taken = owners.Taken,
            HandOffs = owners.HandOffs,
            Overwrites = overwrites,
            Member = method,
            Leases = owners.Leases,
        };

        if(owners.Count > 0)
        {
            var lifetimes = new LocalLifetimes(owners, root);
            var entry = owners.Entered.Aggregate(Nothing, (state, owner) => state.SetItem(owner, Holding.Owned));
            if(method is Constructor { ChainedConstructor: var chained } constructor)
            {
                entry = lifetimes.Passed(constructor.ChainArgumentsList, chained?.ParametersList, chained, entry)
                    .Aggregate(entry, (state, passed) => state.SetItem(passed.Item1, Holding.Unowned));
            }

            lifetimes.Solve(graph ?? FlowGraphs.Shared.GraphOf(root), plan, entry);
            plan.Settle();
        }

        return plan;
    }

    public Holdings Join(Holdings left, Holdings right)
    {
        var joined = left;

        foreach(var (owner, holding) in right)
        {
            joined = joined.SetItem(owner, joined.TryGetValue(owner, out var other) ? other | holding : holding);
        }

        return joined;
    }

    public bool Same(Holdings left, Holdings right)
    {
        return left.Count == right.Count
            && left.All(pair => right.TryGetValue(pair.Key, out var holding) && holding == pair.Value);
    }

    public Holdings Transfer(Holdings state, FlowStep step)
    {
        state = HandedEarly(state, step);
        foreach(var (owner, owned, at) in Changes(state, step).Where(change => state.ContainsKey(change.Owner)))
        {
            state = state.SetItem(owner, owned ? Holding.Owned
                : partials.Contains(at) && state.TryGetValue(owner, out var held) ? held | Holding.Unowned
                : Holding.Unowned);
        }

        if(step is { Kind: FlowStepKind.Evaluate, Node: Expression expression } && owners.Owns(expression))
        {
            state = state.SetItem(expression, Holding.Owned);
        }

        switch(step)
        {
            case { Kind: FlowStepKind.Declare, Node: LocalDeclarationStatement declaration } when owners.Owns(declaration.Local):
                return state.SetItem(declaration.Local, declaration.Initializer is null ? Holding.Unowned : Holding.Owned);

            case { Kind: FlowStepKind.Introduce or FlowStepKind.Bind, Variable: { } variable } when !owners.Taken.ContainsKey(variable) && owners.Introduced(variable) is { } introduced:
                return state.SetItem(introduced, Holding.Owned);

            case { Kind: FlowStepKind.Enter, Variable: { } entered } when owners.Taken.ContainsKey(entered):
                return state.ContainsKey(entered) ? state : Handed(state, entered);

            case { Kind: FlowStepKind.Leave, Node: var scope }:
                if(owners.ScopeEndingAt(scope) is { Owner: var released } && state.ContainsKey(released))
                {
                    state = state.SetItem(released, Holding.Unowned);
                }

                return state.RemoveRange(state.Keys.Where(owner => owners.IsHome(owner, scope)));

            default:
                return state;
        }
    }

    private Holdings Handed(Holdings state, LocalVariable binding)
    {
        var holder = owners.Taken[binding].Holder;
        return state.TryGetValue(holder, out var handed) ? state.SetItem(binding, handed).SetItem(holder, Holding.Unowned) : state.SetItem(binding, Holding.Unowned);
    }

    private Holdings HandedEarly(Holdings state, FlowStep step)
    {
        return step.Kind == FlowStepKind.Evaluate ? owners.HandedAt(step.Node).Where(binding => !state.ContainsKey(binding)).Aggregate(state, Handed) : state;
    }

    private void Solve(FlowGraph graph, LifetimePlan plan, Holdings entry)
    {
        foreach(var owner in owners.All)
        {
            plan.Cover(owner, LifetimeOwners.AutomaticallyDrops(owner));
        }

        Settle(graph, plan, entry);
    }

    private static InvocationExpression? CallOf(FlowStep step)
    {
        return step.Kind == FlowStepKind.Evaluate ? step.Node as InvocationExpression : null;
    }

    private void Settle(FlowGraph graph, LifetimePlan plan, Holdings entry)
    {
        FlowSolution<Holdings>.Solve(graph, this, entry).Replay((state, step) => Record(state, step, plan));

        foreach(var (closure, nested) in graph.Nested)
        {
            Settle(nested, plan, closure is LocalFunctionStatement && owners.Self is { } self ? Nothing.SetItem(self, Holding.Owned) : Nothing);

            foreach(var (owner, holding) in FlowSolution<Holdings>.Solve(nested, this, Nothing).AtExit)
            {
                if(owners.IsHome(owner, closure) && holding.HasFlag(Holding.Owned))
                {
                    plan.Owe(owner);
                }
            }
        }
    }

    private void Record(Holdings state, FlowStep step, LifetimePlan plan)
    {
        var entering = step is { Kind: FlowStepKind.Enter, Variable: { } entered } ? [entered]
            : step.Kind == FlowStepKind.Evaluate ? owners.HandedAt(step.Node) : [];
        foreach(var binding in entering.Where(owners.Taken.ContainsKey))
        {
            plan.Take(binding);
            plan.Take(owners.Taken[binding].Holder);
        }

        state = HandedEarly(state, step);

        if(step is { Kind: FlowStepKind.Evaluate, Node: AssignmentExpression assignment } && owners.Replaced(assignment) is { } replaced
            && state.TryGetValue(replaced, out var before) && before.HasFlag(Holding.Owned))
        {
            var kept = Moves(assignment.Value, state).Any(moved => ReferenceEquals(moved.Owner, replaced));
            plan.Replace(assignment, replaced, kept ? before | Holding.Unowned : before);
        }

        var call = CallOf(step);
        var entry = call is null ? CallEntry.Certain : CallEntries.Of(call, receiver => owners.OwnerOf(receiver) is not null);

        foreach(var (owner, owned, at) in Changes(state, step))
        {
            var passed = !owned && entry is not CallEntry.Certain && !(call?.Receiver is MemberAccessExpression { Receiver: var receiver }
                && (ReferenceEquals(receiver, at) || Rules.OwnershipAnalyzer.Selected(receiver).Any(leaf => ReferenceEquals(leaf, at))));
            plan.Mark(at, owner, owned, passed && entry is CallEntry.Absentable ? call : null);

            if(passed && state.TryGetValue(owner, out var holding) && holding.HasFlag(Holding.Owned))
            {
                plan.Owe(owner);
            }
        }

        if(step.Kind == FlowStepKind.Leave)
        {
            if(owners.ScopeEndingAt(step.Node) is var (scope, released) && state.TryGetValue(released, out var held))
            {
                plan.Scope(scope, released, held);
            }

            foreach(var (owner, holding) in state)
            {
                if(owners.IsHome(owner, step.Node) && holding.HasFlag(Holding.Owned))
                {
                    plan.Owe(owner);
                }
            }
        }

        if(MayThrow(step))
        {
            var after = Transfer(state, step);

            foreach(var (owner, holding) in after)
            {
                if(holding.HasFlag(Holding.Owned))
                {
                    plan.Owe(owner);
                }
            }

            foreach(var scope in Enclosing(step.Node))
            {
                if(owners.ScopeEndingAt(scope.Body) is { Owner: var released } && after.TryGetValue(released, out var held))
                {
                    plan.Scope(scope.Scope, released, held);
                }
            }
        }
    }

    /// <summary>
    /// A throw exits with scopes under the same ownership rules as other exits: finally releases what
    /// their holders still own. Lambda bodies throw when called, so they are outside the written scope.
    /// </summary>
    private void Enclose(Statement scope, Block body)
    {
        var pending = new Stack<object>();
        pending.Push(body);

        while(pending.Count > 0)
        {
            var node = pending.Pop();

            if(!enclosing.TryGetValue(node, out var scopes))
            {
                scopes = [];
                enclosing.Add(node, scopes);
            }

            scopes.Add((scope, body));

            if(node is LambdaExpression or LocalFunctionStatement or AsyncBlockExpression)
            {
                continue;
            }

            foreach(var child in BodyWalker.ChildrenOf(node))
            {
                pending.Push(child);
            }
        }
    }

    private List<(Statement Scope, Block Body)> Enclosing(object node)
    {
        return enclosing.GetValueOrDefault(node) ?? [];
    }

    private IEnumerable<(object Owner, bool Owned, Expression At)> Changes(Holdings state, FlowStep step)
    {
        if(step is { Kind: FlowStepKind.Evaluate, Node: Expression expression } && owners.Owns(expression)
            && ResultTransfers.Source(expression) is { } input && Source(input, state) is { } previous)
        {
            yield return (previous, false, expression);
        }

        if(step is { Kind: FlowStepKind.Evaluate, Node: Expression held } && yielded.Contains(held) && Source(held, state) is { } handed)
        {
            yield return (handed, false, held);
        }

        switch(step)
        {
            case { Kind: FlowStepKind.Evaluate, Node: Expression installed }
                when owners.InstalledFrom(installed) is { } holder && state.ContainsKey(holder):
                yield return (holder, false, installed);
                break;

            case { Kind: FlowStepKind.Declare, Node: LocalDeclarationStatement { Initializer: { } initializer } declaration }
                when owners.Owns(declaration.Local):
                foreach(var (source, at) in Moves(initializer, state))
                {
                    yield return (source, false, at);
                }

                break;

            case { Kind: FlowStepKind.Introduce, Variable: { } introduced }
                when owners.ElementOf(introduced) is { } element && Source(element, state) is { } source:
                yield return (source, false, element);
                break;

            case { Kind: FlowStepKind.Evaluate, Node: AssignmentExpression { IsCoalescing: false } assignment }:
                foreach(var (written, value) in Deconstructions.Pairs(assignment))
                {
                    if(owners.TargetOf(written) is { } target && state.ContainsKey(target))
                    {
                        foreach(var (moved, at) in Moves(value, state))
                        {
                            if(!ReferenceEquals(moved, target) || partials.Contains(at))
                            {
                                yield return (moved, false, at);
                            }
                        }

                        yield return (target, true, assignment);
                    }
                    else if(Keeps(owners.Referred(written)))
                    {
                        foreach(var (stored, at) in Moves(value, state))
                        {
                            yield return (stored, false, at);
                        }
                    }
                }

                break;

            case { Kind: FlowStepKind.Evaluate, Node: AssignmentExpression { IsCoalescing: true } filling }
                when(owners.TargetOf(filling.Target) is { } filled && state.ContainsKey(filled)) || Keeps(owners.Referred(filling.Target)):
                foreach(var (moved, at) in Moves(filling.Value, state))
                {
                    _ = partials.Add(at);
                    yield return (moved, false, at);
                }

                break;

            case { Kind: FlowStepKind.Evaluate, Node: ReplaceExpression replace }:
                foreach(var (owner, at) in Replacing(replace, state))
                {
                    yield return (owner, false, at);
                }

                if(owners.TargetOf(replace.Slot) is { } slot && state.ContainsKey(slot))
                {
                    yield return (slot, !replace.IsTake, replace);
                }

                break;

            case { Kind: FlowStepKind.Evaluate, Node: SwapExpression swap }:
                foreach(var written in Exchanges.Written(swap))
                {
                    if(owners.TargetOf(written) is { } exchanged && state.ContainsKey(exchanged))
                    {
                        yield return (exchanged, true, swap);
                    }
                }

                break;

            case { Kind: FlowStepKind.Evaluate, Node: CompoundAssignmentExpression compound }
                when owners.TargetOf(compound.Target) is { } updated && state.ContainsKey(updated):
                yield return (updated, true, compound);
                break;

            case { Kind: FlowStepKind.Evaluate, Node: ReturnStatement { Value: { } returned } }:
                foreach(var (source, at) in Moves(returned, state))
                {
                    yield return (source, false, at);
                }

                break;

            case { Kind: FlowStepKind.Evaluate, Node: InvocationExpression invocation }:
                foreach(var passed in Passed(invocation.Arguments, invocation.Parameters, invocation.Method, state))
                {
                    yield return passed;
                }

                if(ThisTiers.ReceiverOf(invocation) is { } receiver
                    && (invocation is { Method.Name: "Drop", Receiver: MemberAccessExpression } || ConsumesReceiver(invocation, tiers))
                    && Moves(receiver, state).ToList() is { Count: > 0 } dropped)
                {
                    foreach(var (owner, at) in dropped)
                    {
                        yield return (owner, false, at);
                    }
                }
                else if(invocation is { Receiver: MethodReferenceExpression, Method: { } callee } && (callee.DeclaringType ?? (object?)callee.DeclaringBlock) is not null
                    && (ThisTiers.DropsReceiver(callee) || ConsumesReceiver(invocation, tiers))
                    && owners.Self is { } spent && state.ContainsKey(spent))
                {
                    yield return (spent, false, invocation);
                }

                break;

            case { Kind: FlowStepKind.Evaluate, Node: BinaryExpression { Operator: { } called } binary }:
                foreach(var passed in Passed([binary.Left, binary.Right], called.ParametersList, called, state))
                {
                    yield return passed;
                }

                break;

            case { Kind: FlowStepKind.Evaluate, Node: UnaryExpression { Operator: { } called } unary }:
                foreach(var passed in Passed([unary.Operand], called.ParametersList, called, state))
                {
                    yield return passed;
                }

                break;

            case { Kind: FlowStepKind.Evaluate, Node: CastExpression or ImplicitConversionExpression or IndexExpression }
                when CallArguments.Of(step.Node, OwnedSlots.Clones) is [{ Taken.Ownership: OwnershipKind.Owned, Argument: var converted }]:
                foreach(var (source, at) in Moves(converted, state))
                {
                    yield return (source, false, at);
                }

                break;

            case { Kind: FlowStepKind.Evaluate, Node: NewExpression creation }:
                foreach(var passed in Passed(creation.Arguments, creation.Constructor?.ParametersList, creation.Constructor, state))
                {
                    yield return passed;
                }

                foreach(var entry in creation.Initializer)
                {
                    if(entry.Member is FieldResult { Field: var field } ? Keeps(field) : entry.Member is PropertyResult { Property: var property } && Keeps(property))
                    {
                        foreach(var (stored, at) in Moves(entry.Value, state))
                        {
                            yield return (stored, false, at);
                        }
                    }
                }

                break;
        }
    }

    private IEnumerable<(object Owner, Expression At)> Replacing(ReplaceExpression replace, Holdings state)
    {
        if(!LifetimeOwners.IsRelevantParameter(replace.Value.Type))
        {
            return Moves(replace.Value, state);
        }

        return Source(replace.Value, state) is { } whole ? [(whole, replace.Value)] : [];
    }

    private static bool Keeps(Expression target)
    {
        return target switch
        {
            FieldReferenceExpression { Field: var field } => Keeps(field),
            MemberAccessExpression { Member: FieldResult { Field: var field } } => Keeps(field),
            LocalReferenceExpression { Local: var local } => local.IsRef || local.Parameter is { Modifier.IsRef: true },
            ThisExpression => true,
            PropertyReferenceExpression { Property: var property } => Keeps(property),
            MemberAccessExpression { Member: PropertyResult { Property: var property } } => Keeps(property),
            _ => ThisTiers.OwnedSlot(target) is not null,
        };
    }

    public static bool ConsumesReceiver(InvocationExpression invocation, ThisTiers? tiers = null)
    {
        return invocation.Method is { Modifiers.IsStatic: false } callee && !TaskResult.IsDrop(callee) && (tiers ?? new ThisTiers()).Required(callee) == ThisTier.Owned;
    }

    private static bool Keeps(Field field)
    {
        return !field.Modifiers.IsStatic && (OwnedSlots.IsOwned(field, field.DeclaringType) || IsHeld(field.Type));
    }

    private static bool Keeps(Property property)
    {
        return property is { Modifiers.IsStatic: false, HasBackingStorage: true } && IsHeld(property.Type);
    }

    private IEnumerable<(object, bool, Expression)> Passed(
        IReadOnlyList<Expression> arguments, IReadOnlyList<Parameter>? parameters, Method? callee, Holdings state)
    {
        for(var i = 0; i < arguments.Count; i++)
        {
            var taken = parameters is not null && i < parameters.Count ? ForeignMembers.Taken(parameters[i], callee, arguments[i], OwnedSlots.Clones) : (ParameterModifier?)null;

            if(Lends(taken) || (IsScoped(arguments[i].Type) && taken?.Ownership != OwnershipKind.Owned) || StaysWithCaller(arguments[i].Type, callee))
            {
                continue;
            }

            foreach(var (source, at) in Moves(arguments[i], state))
            {
                yield return (source, false, partials.Contains(at) ? at : Settled(arguments, i, parameters));
            }
        }
    }

    /// <summary>
    /// A delegate's parameter has no holder to complete what it is given, so a relevant task passed through one stays the
    /// caller's to complete (drop-semantics Requirement 7.6); a linear one still moves, as it must have one holder.
    /// </summary>
    internal static bool Shares(IMistType type)
    {
        return TaskResult.Awaits(type) && !IsTracked(type) && OwnedTypes.DisciplineOf(type) == SubstructuralDiscipline.Relevant;
    }

    /// <summary>
    /// A relevant value cannot be moved away from its obligation (drop-semantics 6.3), so one passed to a delegate or a .NET
    /// parameter is still released by the caller's scope, whatever its static type: a delegate's target may be a lambda over a
    /// concrete type, which releases nothing it is given. A Mist parameter's body releases what it is given. One kind keeps
    /// the hand-off: a task given to .NET, whose completion .NET takes over.
    /// </summary>
    internal static bool StaysWithCaller(IMistType type, object? callee)
    {
        return OwnedTypes.DisciplineOf(type) == SubstructuralDiscipline.Relevant
            && (callee is null ? Shares(type) || !TaskResult.Awaits(type) : ForeignMembers.Is(callee) && !TaskResult.Awaits(type));
    }

    private static Expression Settled(IReadOnlyList<Expression> arguments, int handed, IReadOnlyList<Parameter>? parameters)
    {
        for(var last = arguments.Count - 1; last > handed; last--)
        {
            if(MayThrow(arguments[last]))
            {
                return HasNaturalType(arguments[last]) && !ByReference(parameters, last) ? arguments[last] : arguments[handed];
            }
        }

        return arguments[handed];
    }

    private static bool ByReference(IReadOnlyList<Parameter>? parameters, int index)
    {
        return parameters is not null && index < parameters.Count && parameters[index].Modifier.IsRef;
    }

    private static bool Lends(ParameterModifier? taken)
    {
        return taken is { IsRef: true } or { Ownership: OwnershipKind.Frozen or OwnershipKind.Borrowed };
    }

    private IEnumerable<(object Owner, Expression At)> Moves(Expression value, Holdings state)
    {
        if(value is CloneExpression pending && LocalOwnership.IsElided(pending))
        {
            value = pending.Source;
        }

        if(Source(value, state) is { } whole)
        {
            yield return (whole, value);
            yield break;
        }

        if(Rules.OwnershipAnalyzer.Unwrapped(value) is not (SwitchExpression or CoalesceExpression))
        {
            yield break;
        }

        foreach(var leaf in Rules.OwnershipAnalyzer.Selected(value))
        {
            if(Source(leaf, state) is { } owner)
            {
                _ = partials.Add(leaf);
                yield return (owner, leaf);
            }
        }
    }

    private object? Source(Expression expression, Holdings state)
    {
        return owners.OwnerOf(expression) switch
        {
            { } owner when state.ContainsKey(owner) => owner,
            LocalVariable binding when owners.Taken.ContainsKey(binding) && owners.TakenAt(binding, expression) => binding,
            LocalVariable binding when owners.Taken.TryGetValue(binding, out var taken) && state.ContainsKey(taken.Holder) => taken.Holder,
            _ => null,
        };
    }

    private bool MayThrow(FlowStep step)
    {
        return step.Kind == FlowStepKind.Evaluate && !callees.Contains(step.Node) && step.Node switch
        {
            AssignmentExpression { Target: LocalReferenceExpression } => false,
            Expression expression => MayThrow(expression),
            ReturnStatement or BreakStatement or LocalFunctionStatement or ObjectInitializerAssignment => false,
            _ => true,
        };
    }

    private static bool MayThrow(Expression expression)
    {
        if(expression is CloneExpression pending && LocalOwnership.IsElided(pending))
        {
            return MayThrow(pending.Source);
        }

        return expression is not (LiteralExpression or LocalReferenceExpression or ThisExpression or DefaultExpression
            or LambdaExpression or FunctionReferenceExpression or MethodGroupExpression or MethodReferenceExpression
            or TypeReferenceExpression or TypeLiteralExpression or NamespaceReferenceExpression or VoidLiteralExpression or TupleLiteralExpression
            or FieldReferenceExpression { Field.Modifiers.IsStatic: false }
            or MemberAccessExpression { Receiver: ThisExpression, Member: FieldResult { Field.Modifiers.IsStatic: false } });
    }

    private static bool HasNaturalType(Expression expression)
    {
        return expression is InvocationExpression or NewExpression or MemberAccessExpression or FieldReferenceExpression
            or PropertyReferenceExpression or IndexExpression or ElementReadExpression or BinaryExpression or UnaryExpression
            or CastExpression or InterpolatedStringExpression or CloneExpression or ArrayLiteralExpression or ArrayCreationExpression;
    }
}