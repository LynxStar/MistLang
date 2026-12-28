using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Flow;

/// <summary>
/// The caller holds a fresh linear value lent to a frozen or borrowed parameter until the statement
/// ends, or the declaration's scope ends. Loop conditions and steps lend afresh each run and release
/// the last loan as the body begins.
/// </summary>
internal static class LentValues
{
    public static bool ReadonlyTemporary(Expression argument, Parameter parameter, Method? callee, CloneDerivation clones)
    {
        return parameter.Modifier is { IsRef: true, IsReadonly: true, Direction: ByRefDirection.In }
            && !ForeignMembers.Is(callee) && OwnedTypes.IsOwnedValue(argument.Type, clones)
            && Operands.Selected(argument).All(leaf => leaf is NewExpression or CloneExpression
                or InvocationExpression { Signature.Modifiers.IsRef: not true } or ReplaceExpression { DisplacesLoan: false } || IsConversionCall(leaf));
    }

    public static IEnumerable<(Expression Value, Parameter Parameter)> Of(FlowGraphs flowGraphs, object node)
    {
        return flowGraphs.HandoffsOf(node).ArgumentLoans().SelectMany(loan =>
            loan.Lent(flowGraphs).Select(value => (value, (Parameter)loan.Recipient)));
    }

    public static IEnumerable<Expression> HeldReceiver(FlowGraphs flowGraphs, object node, Signatures? signatures = null)
    {
        return flowGraphs.HandoffsOf(node, signatures).Receiver()?.Lent(flowGraphs) ?? [];
    }

    /// <summary>
    /// A temporary used only as a receiver is held for its full expression alone.
    /// </summary>
    public static IEnumerable<Expression> HeldReceivers(FlowGraphs flowGraphs, object scope)
    {
        if(scope is LocalDeclarationStatement { Initializer: { } initializer })
        {
            return ReceiversOf(flowGraphs, initializer);
        }

        var roots = scope switch
        {
            Statement statement when HoldsReceivers(statement) => Roots(statement),
            WhileStatement or ForStatement => RepeatedRoots((Statement)scope),
            Expression body => [body],
            _ => [],
        };

        return Nodes(roots).SelectMany(node => HeldReceiver(flowGraphs, node));
    }

    public static IEnumerable<Expression> HeldReceiversAt(FlowGraphs flowGraphs, object node, object root)
    {
        return node is Statement or LambdaExpression { Body: null } || ReferenceEquals(node, root)
            ? HeldReceivers(flowGraphs, node is LambdaExpression { Result: { } result } ? result : node) : [];
    }

    public static List<Expression> Once(FlowGraphs flowGraphs, Statement statement, LocalTiers? tiers = null)
    {
        if(statement is LocalDeclarationStatement { Initializer: { } initializer } declaration)
        {
            return [.. Initializing(flowGraphs, initializer), .. LoanedBy(flowGraphs, declaration, tiers ?? flowGraphs.Tiers)];
        }

        return In(flowGraphs, Roots(statement), HoldsReceivers(statement) ? node => HeldReceiver(flowGraphs, node) : null, statement as IfStatement);
    }

    /// <summary>
    /// The receivers a root holds beyond what it lends: an if statement ends them once its condition has run.
    /// </summary>
    public static List<Expression> Receivers(FlowGraphs flowGraphs, Expression root)
    {
        var lent = In(flowGraphs, [root], null);
        return [.. Within(flowGraphs, root).Where(value => !lent.Contains(value))];
    }

    public static IEnumerable<Expression> Arguments(FlowGraphs flowGraphs, Expression root)
    {
        return Nodes([root]).SelectMany(node => Of(flowGraphs, node)).Select(lent => lent.Value);
    }

    public static IEnumerable<Expression> Receivers(FlowGraphs flowGraphs, Statement statement)
    {
        return HoldsReceivers(statement) ? Roots(statement).SelectMany(root => Receivers(flowGraphs, root)) : [];
    }

    private static bool HoldsReceivers(Statement statement)
    {
        return statement is ExpressionStatement or ReturnStatement or IfStatement or WithBlockStatement or ForEachStatement or TupleDeconstructionStatement;
    }

    public static IEnumerable<Expression> ReadonlyArgumentTemporaries(FlowGraphs flowGraphs, Expression initializer)
    {
        return Nodes([initializer]).SelectMany(node => Of(flowGraphs, node))
            .Where(lent => lent.Parameter.Modifier is { IsRef: true, IsReadonly: true, Direction: ByRefDirection.In })
            .Select(lent => lent.Value);
    }

    public static IEnumerable<(Expression Value, Expression Taker)> ArgumentTemporaries(FlowGraphs flowGraphs, Expression initializer)
    {
        return Nodes([initializer]).OfType<Expression>().SelectMany(taker => Of(flowGraphs, taker)
            .Where(lent => PatternBindings.Temporary(flowGraphs, lent.Value)).Select(lent => (lent.Value, taker)));
    }

    public static List<Expression> Initializing(FlowGraphs flowGraphs, Expression initializer)
    {
        var kept = Kept(flowGraphs.Clones, initializer);
        return In(flowGraphs, [initializer], node => InitializerReceiver(flowGraphs, node, kept));
    }

    public static IEnumerable<Expression> InitializerReceivers(FlowGraphs flowGraphs, Expression initializer)
    {
        var receivers = ReceiversOf(flowGraphs, initializer).ToList();
        if(receivers.Count == 0 || flowGraphs.Check() is not { } ownership)
        {
            return receivers;
        }

        var switchOwners = Nodes([initializer]).OfType<SwitchExpression>().Select(ownership.SwitchFieldOwner).ToList();
        return receivers.Where(receiver => !switchOwners.Contains(Operands.Unwrapped(receiver)));
    }

    private static IEnumerable<Expression> ReceiversOf(FlowGraphs flowGraphs, Expression initializer)
    {
        var kept = Kept(flowGraphs.Clones, initializer);
        return Nodes([initializer]).SelectMany(node => InitializerReceiver(flowGraphs, node, kept));
    }

    private static IEnumerable<Expression> InitializerReceiver(FlowGraphs flowGraphs, object node, HashSet<Expression> kept)
    {
        var receiver = flowGraphs.HandoffsOf(node).Receiver();
        return OwnersOfLentFields(flowGraphs, node).Concat(receiver?.EndsWithInitializer(kept) == true ? receiver.Lent(flowGraphs) : []);
    }

    private static IEnumerable<Expression> OwnersOfLentFields(FlowGraphs flowGraphs, object node)
    {
        return Of(flowGraphs, node).Select(lent => lent.Value).OfType<LocalReferenceExpression>()
            .Where(owner => !BodyWalker.ChildrenOf(node).OfType<Expression>().SelectMany(Operands.Selected).Contains(owner));
    }

    /// <summary>
    /// The calls and reads through which a declared local keeps part of what they are made on: every read under a
    /// yielded owned value or a by-reference property, and every task the initializer does not itself await or that a
    /// stack-only value made, which no hold can keep across the await. A read that only passes through an owned field
    /// to copy something out keeps nothing, so its fresh receiver ends with the statement.
    /// </summary>
    private static HashSet<Expression> Kept(CloneDerivation clones, Expression initializer)
    {
        var kept = Unawaited(initializer).ToHashSet<Expression>(ReferenceEqualityComparer.Instance);
        foreach(var leaf in Operands.Selected(initializer))
        {
            var keeps = OwnedTypes.IsOwnedValue(leaf.Type, clones);
            for(var read = leaf as MemberAccessExpression; read is not null; read = Operands.Unwrapped(read.Receiver) as MemberAccessExpression)
            {
                keeps |= SourcePlace.Of(read).ReturnsRef;
                if(keeps)
                {
                    _ = kept.Add(read);
                }
            }
        }

        return kept;
    }

    private static IEnumerable<Expression> Unawaited(Expression initializer)
    {
        var tasks = Nodes([initializer]).OfType<Expression>().Where(made => TaskResult.Awaits(made.Type)).ToList();
        if(tasks.Count == 0)
        {
            return [];
        }

        var awaited = Nodes([.. Nodes([initializer]).OfType<Expression>().Select(TaskResult.Dropped).OfType<Expression>()])
            .ToHashSet(ReferenceEqualityComparer.Instance);
        return tasks.Where(task => !awaited.Contains(task) || MadeOnStackOnly(task));
    }

    private static bool MadeOnStackOnly(Expression task)
    {
        var receiver = task switch
        {
            InvocationExpression call => Operands.ReceiverOf(call),
            MemberAccessExpression read => read.Receiver,
            _ => null,
        };

        return receiver is not null && RefStructs.Is(receiver.Type);
    }

    public static IEnumerable<Expression> LoanedBy(FlowGraphs flowGraphs, LocalDeclarationStatement declaration, LocalTiers tiers)
    {
        return flowGraphs.HandoffsOf(declaration).DeclarationLoan(tiers)?.Lent(flowGraphs) ?? [];
    }

    public static bool IsConversionCall(Expression leaf)
    {
        return leaf is CastExpression { IsConditional: false } or ImplicitConversionExpression
            && CallArguments.Callee(leaf) is CastOperator { Modifiers.IsIntrinsic: false, Modifiers.IsRef: false, CopiesClone: false, ClonesThrough: null } conversion
            && !ForeignMembers.Is(conversion);
    }

    public static IEnumerable<Expression> HeldBy(FlowGraphs flowGraphs, Statement statement)
    {
        return HeldOperands.Of(flowGraphs, statement).Concat(HeldWithin(flowGraphs, [.. Roots(statement), .. RepeatedRoots(statement)]));
    }

    public static IEnumerable<Expression> HeldWithin(FlowGraphs flowGraphs, IReadOnlyList<Expression> roots)
    {
        return Nodes(roots).SelectMany(node => HeldOperands.Of(flowGraphs, node));
    }

    public static List<Expression> Within(FlowGraphs flowGraphs, Expression root)
    {
        return In(flowGraphs, [root], node => HeldReceiver(flowGraphs, node));
    }

    public static List<Expression> Repeated(FlowGraphs flowGraphs, Statement statement)
    {
        return In(flowGraphs, RepeatedRoots(statement), node => HeldReceiver(flowGraphs, node), statement);
    }

    private static IReadOnlyList<Expression> RepeatedRoots(Statement statement)
    {
        return statement switch
        {
            WhileStatement loop => [loop.Condition],
            ForStatement loop => [.. new[] { loop.Condition, loop.Iterator }.OfType<Expression>()],
            _ => [],
        };
    }

    private static IReadOnlyList<Expression> Roots(Statement statement)
    {
        return statement switch
        {
            ExpressionStatement evaluated => [evaluated.Expression],
            RefRebindStatement rebind => [rebind.Source],
            LocalDeclarationStatement { Initializer: { } initializer } => [initializer],
            ReturnStatement { Value: { } returned } => [returned],
            TupleDeconstructionStatement deconstruction => [deconstruction.Initializer],
            ForEachStatement loop => [loop.Collection],
            WithBlockStatement scope => [scope.Value],
            IfStatement branch => Conditions(branch),
            ForStatement { Initializer: { } initializer and not ExpressionStatement } => Roots(initializer),
            _ => [],
        };
    }

    private static List<Expression> Conditions(IfStatement branch)
    {
        return branch.ElseBranch is IfStatement next ? [branch.Condition, .. Conditions(next)] : [branch.Condition];
    }

    public static Expression? ResultCarrierOf(FlowGraphs flowGraphs, object node)
    {
        var carrier = node switch
        {
            ResultPropagationExpression propagation => propagation.Operand,
            MemberAccessExpression { MemberName: "Value" } read => ResultTransfers.Source(read),
            _ => null,
        };
        return carrier is not null && ResultTypes.Of(carrier.Type) is not null && LocalLifetimes.IsTracked(flowGraphs, carrier.Type)
            && carrier is not (LocalReferenceExpression or FieldReferenceExpression or MemberAccessExpression)
                ? carrier : null;
    }

    public static IEnumerable<Expression> HeldScrutinees(FlowGraphs flowGraphs, IReadOnlyList<object> nodes)
    {
        var hosts = new Dictionary<object, object?>(ReferenceEqualityComparer.Instance);
        foreach(var (node, host) in nodes.SelectMany(HostedBy))
        {
            hosts[node] = host;
        }

        return nodes.Select(node => HeldScrutinee(flowGraphs, node, hosts.GetValueOrDefault(node))).OfType<Expression>();
    }

    private static IEnumerable<(object Node, object? Host)> HostedBy(object node)
    {
        return node switch
        {
            IfStatement branch => Hosted([branch.Condition], branch),
            Statement statement => Hosted(RepeatedRoots(statement), statement),
            SwitchArm arm => Hosted([arm], null),
            _ => [],
        };
    }

    private static Expression? HeldScrutinee(FlowGraphs flowGraphs, object node, object? host)
    {
        return node is IsPatternExpression test && PatternBindings.PatternTemporary(flowGraphs, test.Scrutinee, host)
            && Operands.Unwrapped(test.Scrutinee) is not ResultPropagationExpression
            && !PatternBindings.HasOwner(flowGraphs, test, host) ? test.Scrutinee : null;
    }

    private static List<Expression> In(FlowGraphs flowGraphs, IReadOnlyList<Expression> roots, Func<object, IEnumerable<Expression>>? receiversOf, Statement? scope = null)
    {
        var lent = new List<Expression>();
        var ownership = receiversOf is not null ? flowGraphs.Check() : null;
        var switchOwners = new HashSet<Expression>(ReferenceEqualityComparer.Instance);

        foreach(var (node, host) in Hosted(roots, scope))
        {
            lent.AddRange(Of(flowGraphs, node).Select(found => found.Value));
            if(node is SwitchExpression choice && ownership?.SwitchFieldOwner(choice) is { } owner)
            {
                _ = switchOwners.Add(owner);
            }

            foreach(var receiver in receiversOf?.Invoke(node) ?? [])
            {
                if(!switchOwners.Contains(Operands.Unwrapped(receiver)) && !lent.Contains(receiver))
                {
                    lent.Add(receiver);
                }
            }

            if(HeldScrutinee(flowGraphs, node, host) is { } scrutinee && !lent.Contains(scrutinee))
            {
                lent.Add(scrutinee);
            }

            if(ResultCarrierOf(flowGraphs, node) is { } carrier && !lent.Contains(carrier))
            {
                lent.Add(carrier);
            }
        }

        return lent;
    }

    private static IEnumerable<object> Nodes(IReadOnlyList<Expression> roots)
    {
        return Hosted(roots, null).Select(hosted => hosted.Node);
    }

    /// <summary>
    /// Every node under <paramref name="roots"/> with the scope its pattern names live in, which must be the scope
    /// <see cref="PatternBindings.Sites"/> hands their temporaries over in: the innermost arm, a loop's step, or the statement.
    /// </summary>
    private static IEnumerable<(object Node, object? Host)> Hosted(IReadOnlyList<object> roots, Statement? scope)
    {
        var step = (scope as ForStatement)?.Iterator;
        var pending = new Stack<(object Node, object? Host)>(roots.Reverse().Select(root => (root, ReferenceEquals(root, step) ? root : scope)));

        while(pending.Count > 0)
        {
            var (node, host) = pending.Pop();

            if(node is LambdaExpression or AsyncBlockExpression or Block or AsyncExpression { IsLift: true })
            {
                continue;
            }

            foreach(var child in BodyWalker.ChildrenOf(node).Reverse())
            {
                pending.Push((child, node is SwitchArm ? node : host));
            }

            yield return (node, host);
        }
    }
}