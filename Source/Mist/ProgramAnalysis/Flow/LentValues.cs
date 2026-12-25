using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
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

    public static IEnumerable<(Expression Value, Parameter Parameter)> Of(object node)
    {
        var (arguments, parameters) = node switch
        {
            InvocationExpression invocation => (invocation.Arguments, invocation.Parameters),
            NewExpression creation => (creation.Arguments, creation.Constructor?.ParametersList),
            UnaryExpression { Operator: { Modifiers.IsIntrinsic: false } unary } argument => ([argument.Operand], unary.ParametersList),
            BinaryExpression { Operator: { Modifiers.IsIntrinsic: false } binary } argument => ([argument.Left, argument.Right], binary.ParametersList),
            CompoundAssignmentExpression { Operator: { Modifiers.IsIntrinsic: false, ParametersList: [_, var right] } } compound
                => ([compound.Value], [right]),
            CastExpression { IsConditional: false, Operator: { Modifiers.IsIntrinsic: false, CopiesClone: false, ClonesThrough: null } cast } argument
                => ([argument.Operand], [cast.SourceParameter]),
            ImplicitConversionExpression { Operator: { Modifiers.IsIntrinsic: false, CopiesClone: false, ClonesThrough: null } cast } argument
                => ([argument.Operand], [cast.SourceParameter]),
            _ => ([], null),
        };

        for(var i = 0; i < arguments.Count && parameters is not null; i++)
        {
            var slot = ValuePack.SlotOf(parameters, arguments.Count, i);
            if(slot >= parameters.Count)
            {
                continue;
            }

            var parameter = parameters[slot];
            var byLocation = LendingConvention.LendsStorage(parameter, arguments[i].Type);
            var readonlyTemporary = ReadonlyTemporary(arguments[i], parameter, CallArguments.Callee(node), FlowGraphs.Shared.Clones);
            if(!byLocation && !readonlyTemporary && (node is not (InvocationExpression or NewExpression)
                || parameter.Modifier is not { IsRef: false, Ownership: OwnershipKind.Frozen or OwnershipKind.Borrowed }))
            {
                continue;
            }

            var fresh = Fresh(arguments[i], byLocation || readonlyTemporary, yieldedOwners: true);
            foreach(var leaf in PatternBindings.YieldedBy(arguments[i]).Concat(fresh).Concat(PatternBindings.LentTemporaries(arguments[i])).Distinct())
            {
                yield return (leaf, parameter);
            }
        }
    }

    public static IEnumerable<Expression> HeldReceiver(object node, Signatures? signatures = null)
    {
        var (receiver, method) = node switch
        {
            InvocationExpression { Receiver: MemberAccessExpression { Receiver: var called } } call => (called, call.Method),
            MemberAccessExpression { MovesReceiver: false, Member: not (null or MethodGroupResult) } access => (access.Receiver, null),
            IndexExpression element => (element.Receiver, null),
            CloneExpression copy when FlowGraphs.Shared.Check()?.RunsClone(copy) == true => (copy.Source, null),
            _ => (null, null),
        };

        if(receiver is null || (method is not null && TakesThis(method, signatures)))
        {
            return [];
        }

        return Operands.Unwrapped(receiver) switch
        {
            SwitchExpression or CoalesceExpression => Operands.Selected(receiver).SelectMany<Expression, Expression>(leaf =>
                IsHeldTemporary(leaf) ? [leaf] : PatternBindings.YieldedOwners(receiver, leaf))
                .Concat(PatternBindings.LentTemporaries(receiver)),
            _ => IsHeldTemporary(receiver) ? [receiver] : [],
        };
    }

    private static bool IsHeldTemporary(Expression value)
    {
        return (Operands.Unwrapped(value) is ArrayLiteralExpression && LocalLifetimes.IsTracked(value.Type))
            || (PatternBindings.Temporary(value)
                && (Operands.Unwrapped(value) is not ResultPropagationExpression propagated || ResultCarrierOf(propagated) is not null));
    }

    internal static bool TakesThis(Method method, Signatures? signatures = null)
    {
        return method.Name == "Drop" || method.DeclaredThisTier is ThisTier.Owned
            || (signatures ?? FlowGraphs.Shared.Check()?.Signatures)?.Of(method).Level is ThisTier.Owned;
    }

    /// <summary>
    /// A temporary used only as a receiver is held for its full expression alone.
    /// </summary>
    public static IEnumerable<Expression> HeldReceivers(object scope)
    {
        if(scope is LocalDeclarationStatement { Initializer: { } initializer })
        {
            return ReceiversOf(initializer);
        }

        var roots = scope switch
        {
            Statement statement when HoldsReceivers(statement) => Roots(statement),
            WhileStatement or ForStatement => RepeatedRoots((Statement)scope),
            Expression body => [body],
            _ => [],
        };

        return Nodes(roots).SelectMany(node => HeldReceiver(node));
    }

    public static IEnumerable<Expression> HeldReceiversAt(object node, object root)
    {
        return node is Statement or LambdaExpression { Body: null } || ReferenceEquals(node, root)
            ? HeldReceivers(node is LambdaExpression { Result: { } result } ? result : node) : [];
    }

    public static List<Expression> Once(Statement statement, LocalTiers? tiers = null)
    {
        if(statement is LocalDeclarationStatement { Initializer: { } initializer } declaration)
        {
            return [.. Initializing(initializer), .. LoanedBy(declaration, tiers ?? LocalTiers.Current)];
        }

        return In(Roots(statement), HoldsReceivers(statement) ? node => HeldReceiver(node) : null, statement as IfStatement);
    }

    /// <summary>
    /// The receivers a root holds beyond what it lends: an if statement ends them once its condition has run.
    /// </summary>
    public static List<Expression> Receivers(Expression root)
    {
        var lent = In([root], null);
        return [.. Within(root).Where(value => !lent.Contains(value))];
    }

    public static IEnumerable<Expression> Arguments(Expression root)
    {
        return Nodes([root]).SelectMany(Of).Select(lent => lent.Value);
    }

    public static IEnumerable<Expression> Receivers(Statement statement)
    {
        return HoldsReceivers(statement) ? Roots(statement).SelectMany(Receivers) : [];
    }

    private static bool HoldsReceivers(Statement statement)
    {
        return statement is ExpressionStatement or ReturnStatement or IfStatement or WithBlockStatement or ForEachStatement or TupleDeconstructionStatement;
    }

    public static IEnumerable<Expression> ReadonlyArgumentTemporaries(Expression initializer)
    {
        return Nodes([initializer]).SelectMany(Of)
            .Where(lent => lent.Parameter.Modifier is { IsRef: true, IsReadonly: true, Direction: ByRefDirection.In })
            .Select(lent => lent.Value);
    }

    public static IEnumerable<(Expression Value, Expression Taker)> ArgumentTemporaries(Expression initializer)
    {
        return Nodes([initializer]).OfType<Expression>().SelectMany(taker => Of(taker)
            .Where(lent => PatternBindings.Temporary(lent.Value)).Select(lent => (lent.Value, taker)));
    }

    public static List<Expression> Initializing(Expression initializer)
    {
        var kept = Kept(initializer);
        return In([initializer], node => InitializerReceiver(node, kept));
    }

    public static IEnumerable<Expression> InitializerReceivers(Expression initializer)
    {
        var receivers = ReceiversOf(initializer).ToList();
        if(receivers.Count == 0 || FlowGraphs.Shared.Check() is not { } ownership)
        {
            return receivers;
        }

        var switchOwners = Nodes([initializer]).OfType<SwitchExpression>().Select(ownership.SwitchFieldOwner).ToList();
        return receivers.Where(receiver => !switchOwners.Contains(Operands.Unwrapped(receiver)));
    }

    private static IEnumerable<Expression> ReceiversOf(Expression initializer)
    {
        var kept = Kept(initializer);
        return Nodes([initializer]).SelectMany(node => InitializerReceiver(node, kept));
    }

    private static IEnumerable<Expression> InitializerReceiver(object node, HashSet<Expression> kept)
    {
        return OwnersOfLentFields(node).Concat(node switch
        {
            InvocationExpression { Method.Modifiers.IsRef: false } call when !kept.Contains(call) => HeldReceiver(call),
            MemberAccessExpression { Member: not PropertyResult { Property.Modifiers.IsRef: true } } read when !kept.Contains(read) => HeldReceiver(read),
            IndexExpression { Indexer.Modifiers.IsRef: not true } element when !kept.Contains(element) => HeldReceiver(element),
            CloneExpression copy => HeldReceiver(copy),
            _ => [],
        });
    }

    private static IEnumerable<Expression> OwnersOfLentFields(object node)
    {
        return Of(node).Select(lent => lent.Value).OfType<LocalReferenceExpression>()
            .Where(owner => !BodyWalker.ChildrenOf(node).OfType<Expression>().SelectMany(Operands.Selected).Contains(owner));
    }

    /// <summary>
    /// The calls and reads through which a declared local keeps part of what they are made on: every read under a
    /// yielded owned value or a by-reference property, and every task the initializer does not itself await or that a
    /// stack-only value made, which no hold can keep across the await. A read that only passes through an owned field
    /// to copy something out keeps nothing, so its fresh receiver ends with the statement.
    /// </summary>
    private static HashSet<Expression> Kept(Expression initializer)
    {
        var kept = Unawaited(initializer).ToHashSet<Expression>(ReferenceEqualityComparer.Instance);
        foreach(var leaf in Operands.Selected(initializer))
        {
            var keeps = OwnedTypes.IsOwnedValue(leaf.Type, FlowGraphs.Shared.Clones);
            for(var read = leaf as MemberAccessExpression; read is not null; read = Operands.Unwrapped(read.Receiver) as MemberAccessExpression)
            {
                keeps |= read.Member is PropertyResult { Property.Modifiers.IsRef: true };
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

    public static IEnumerable<Expression> LoanedBy(LocalDeclarationStatement declaration, LocalTiers tiers)
    {
        if(declaration.Initializer is not { } value
            || !(tiers.IsLoan(declaration.Local) || declaration.Local.Ownership is OwnershipKind.Borrowed or OwnershipKind.Frozen))
        {
            return [];
        }

        return Fresh(value);
    }

    private static IEnumerable<Expression> Fresh(Expression value, bool byLocation = false, bool yieldedOwners = false)
    {
        return Operands.SelectedPayloads(value).SelectMany<Expression, Expression>(leaf => LocalLifetimes.IsTracked(leaf.Type) && fresh(leaf) ? [leaf]
            : yieldedOwners ? PatternBindings.YieldedOwners(value, leaf) : []);

        bool fresh(Expression leaf)
        {
            return leaf switch
            {
                InvocationExpression { Method.ReturnsWholeLoan: true } => false,
                InvocationExpression { Signature.Modifiers.IsRef: true } => !byLocation,
                NewExpression or CloneExpression or InvocationExpression or ArrayLiteralExpression => true,
                ReplaceExpression replace => !replace.DisplacesLoan,
                CompoundAssignmentExpression compound => byLocation && StorageLocations.NotALocation(compound.Target) is not null,
                _ => IsConversionCall(leaf),
            };
        }
    }

    public static bool IsConversionCall(Expression leaf)
    {
        return leaf is CastExpression { IsConditional: false } or ImplicitConversionExpression
            && CallArguments.Callee(leaf) is CastOperator { Modifiers.IsIntrinsic: false, Modifiers.IsRef: false, CopiesClone: false, ClonesThrough: null } conversion
            && !ForeignMembers.Is(conversion);
    }

    public static IEnumerable<Expression> HeldBy(Statement statement)
    {
        return HeldOperands.Of(statement).Concat(HeldWithin([.. Roots(statement), .. RepeatedRoots(statement)]));
    }

    public static IEnumerable<Expression> HeldWithin(IReadOnlyList<Expression> roots)
    {
        return Nodes(roots).SelectMany(HeldOperands.Of);
    }

    public static List<Expression> Within(Expression root)
    {
        return In([root], node => HeldReceiver(node));
    }

    public static List<Expression> Repeated(Statement statement)
    {
        return In(RepeatedRoots(statement), node => HeldReceiver(node), statement);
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

    public static Expression? ResultCarrierOf(object node)
    {
        var carrier = node switch
        {
            ResultPropagationExpression propagation => propagation.Operand,
            MemberAccessExpression { MemberName: "Value" } read => ResultTransfers.Source(read),
            _ => null,
        };
        return carrier is not null && ResultTypes.Of(carrier.Type) is not null && LocalLifetimes.IsTracked(carrier.Type)
            && carrier is not (LocalReferenceExpression or FieldReferenceExpression or MemberAccessExpression)
                ? carrier : null;
    }

    public static IEnumerable<Expression> HeldScrutinees(IReadOnlyList<object> nodes)
    {
        var hosts = new Dictionary<object, object?>(ReferenceEqualityComparer.Instance);
        foreach(var (node, host) in nodes.SelectMany(HostedBy))
        {
            hosts[node] = host;
        }

        return nodes.Select(node => HeldScrutinee(node, hosts.GetValueOrDefault(node))).OfType<Expression>();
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

    private static Expression? HeldScrutinee(object node, object? host)
    {
        return node is IsPatternExpression test && PatternBindings.PatternTemporary(test.Scrutinee, host)
            && Operands.Unwrapped(test.Scrutinee) is not ResultPropagationExpression
            && !PatternBindings.HasOwner(test, host) ? test.Scrutinee : null;
    }

    private static List<Expression> In(IReadOnlyList<Expression> roots, Func<object, IEnumerable<Expression>>? receiversOf, Statement? scope = null)
    {
        var lent = new List<Expression>();
        var ownership = receiversOf is not null ? FlowGraphs.Shared.Check() : null;
        var switchOwners = new HashSet<Expression>(ReferenceEqualityComparer.Instance);

        foreach(var (node, host) in Hosted(roots, scope))
        {
            lent.AddRange(Of(node).Select(found => found.Value));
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

            if(HeldScrutinee(node, host) is { } scrutinee && !lent.Contains(scrutinee))
            {
                lent.Add(scrutinee);
            }

            if(ResultCarrierOf(node) is { } carrier && !lent.Contains(carrier))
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