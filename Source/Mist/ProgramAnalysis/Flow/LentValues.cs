using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Flow;

/// <summary>
/// The caller holds a fresh linear value lent to a frozen or borrowed parameter, tested by a pattern or read through a field,
/// until the statement ends, or the declaration's scope ends. Loop conditions and steps lend afresh each run and release
/// the last loan as the body begins.
/// </summary>
internal static class LentValues
{
    public static IEnumerable<(Expression Value, Parameter Parameter)> Of(object node)
    {
        foreach(var (argument, parameter) in Lending(node))
        {
            foreach(var made in Made(argument, FreshLeaves.All))
            {
                yield return (made, parameter);
            }
        }
    }

    private static IEnumerable<(Expression Argument, Parameter Parameter)> Lending(object node)
    {
        var (arguments, parameters) = node switch
        {
            InvocationExpression invocation => (invocation.Arguments, invocation.Parameters),
            NewExpression creation => (creation.Arguments, creation.Constructor?.ParametersList),
            BinaryExpression { Operator: { } called } binary => ([binary.Left, binary.Right], called.ParametersList),
            UnaryExpression { Operator: { } called } unary => ([unary.Operand], called.ParametersList),
            _ => ([], null),
        };

        for(var i = 0; i < arguments.Count && parameters is not null && i < parameters.Count; i++)
        {
            if(parameters[i].Modifier is { IsRef: false, Ownership: OwnershipKind.Frozen or OwnershipKind.Borrowed })
            {
                yield return (arguments[i], parameters[i]);
            }
        }
    }

    public static Expression? Receiver(object node)
    {
        return ReceiverSlot(node) is { } receiver && (FreshLeaves.All(receiver) || Made(receiver, FreshLeaves.All).Any()) ? receiver : null;
    }

    private static Expression? ReceiverSlot(object node)
    {
        if(node is MemberAccessExpression { Member: PropertyResult { Property.Modifiers.IsStatic: false }, Receiver: var read })
        {
            return read;
        }

        return node is InvocationExpression { Method: { Modifiers.IsStatic: false } callee, Receiver: MemberAccessExpression { Receiver: var receiver } } invocation
            && callee is not { Name: "Drop", ParametersList.Count: 0 } && !ReferenceEquals(ResultCarrierOf(node), receiver)
            && !LocalLifetimes.ConsumesReceiver(invocation)
                ? receiver
                : null;
    }

    /// <summary>
    /// The arms of a lent selection that yield their own owning pattern variable (ownership-v3 Requirements 10.2 and 10.3), which
    /// the statement holds once the arm hands it over and releases after the lend, as it does a fresh arm; the variable's own
    /// release at the arm's end then finds it handed (<see cref="LocalLifetimes"/>).
    /// </summary>
    private static IEnumerable<Expression> ArmOwners(Expression value, Func<LocalVariable, bool> yields)
    {
        switch(Rules.OwnershipAnalyzer.Unwrapped(value))
        {
            case SwitchExpression choice:
                var sites = PatternBindings.Sites([choice]);
                foreach(var arm in choice.Arms)
                {
                    foreach(var leaf in Rules.OwnershipAnalyzer.Selected(arm.Result))
                    {
                        if(Rules.OwnershipAnalyzer.Unwrapped(leaf) is LocalReferenceExpression { Local: var bound } reference && yields(bound)
                            && LocalLifetimes.IsTracked(reference.Type) && sites.Any(site => ReferenceEquals(site.Test, arm) && ReferenceEquals(site.Binding, bound)))
                        {
                            yield return reference;
                        }
                    }

                    foreach(var nested in ArmOwners(arm.Result, yields))
                    {
                        yield return nested;
                    }
                }

                break;

            case CoalesceExpression coalesce:
                foreach(var leaf in ArmOwners(coalesce.Left, yields).Concat(ArmOwners(coalesce.Right, yields)))
                {
                    yield return leaf;
                }

                break;
        }
    }

    private static IEnumerable<Expression> Positions(object node)
    {
        foreach(var (argument, _) in Lending(node))
        {
            yield return argument;
        }

        if(ReceiverSlot(node) is { } receiver)
        {
            yield return receiver;
        }

        foreach(var slot in LendingSlots.Of(node).Where(slot => !slot.Passed))
        {
            yield return slot.Value;
        }
    }

    public static IReadOnlySet<Expression> Yielded(object root, LocalOwnership? ownership, Func<LocalVariable, bool> yields)
    {
        var found = new HashSet<Expression>(ReferenceEqualityComparer.Instance);
        foreach(var node in BodyWalker.DescendantsAndSelf(root))
        {
            var held = node switch
            {
                Statement statement => [.. Once(statement, ownership, yields), .. Repeated(statement, yields)],
                LambdaExpression { Result: { } result } => Within(result, yields: yields),
                Expression expression when ReferenceEquals(expression, root) => Within(expression, yields: yields),
                _ => [],
            };

            found.UnionWith(held.Where(value => value is LocalReferenceExpression { Local: var bound } && yields(bound)));
        }

        return found;
    }

    public static List<Expression> Located(Statement statement)
    {
        return Located(statement switch
        {
            WhileStatement or ForStatement => [.. Roots(statement), .. RepeatedRoots(statement)],
            _ => Roots(statement),
        });
    }

    public static List<Expression> Located(IReadOnlyList<Expression> roots)
    {
        return [.. Walked(roots).SelectMany(Unlent)];
    }

    private static IEnumerable<Expression> Unlent(object node)
    {
        var located = (CallArguments.Of(node, OwnedSlots.Clones) ?? []).Where(pair => LendingConvention.ByLocation(pair.Parameter)
            && !LocalLifetimes.IsTracked(pair.Argument.Type) && FreshLeaves.All(pair.Argument)).Select(pair => pair.Argument);
        return node is InvocationExpression { Method: { } callee, Receiver: MemberAccessExpression { IsConditional: false } } && Receiver(node) is { } receiver
            && !LocalLifetimes.IsTracked(receiver.Type)
            && StructReceivers.ByLocation(callee)
                ? located.Prepend(receiver)
                : located;
    }

    public static List<Expression> Once(Statement statement, LocalOwnership? ownership = null, Func<LocalVariable, bool>? yields = null)
    {
        var lent = In(Roots(statement), statement, yields);
        var extra = statement switch
        {
            LocalDeclarationStatement declaration => [.. LoanedBy(declaration, ownership),
                .. yields is not null && IsLoaned(declaration, ownership) ? ArmOwners(declaration.Initializer!, yields) : []],
            ExpressionStatement or ForEachStatement => [.. Slotted(statement),
                .. yields is null ? [] : LendingSlots.Of(statement).SelectMany(slot => ArmOwners(slot.Value, yields))],
            _ => Array.Empty<Expression>(),
        };

        return [.. lent, .. extra.Where(value => !lent.Contains(value)).Distinct()];
    }

    public static IEnumerable<Expression> Slotted(object node)
    {
        var held = new HashSet<Expression>(Of(node).Select(found => found.Value).Concat(CarriersOf(node)), ReferenceEqualityComparer.Instance);
        if(Receiver(node) is { } receiver && LocalLifetimes.IsTracked(receiver.Type))
        {
            held.UnionWith(Made(receiver, FreshLeaves.All));
        }

        return LendingSlots.Of(node).SelectMany(slot => Made(slot.Value, FreshLeaves.All, leaf => LocalLifetimes.IsOwed(leaf.Type)
                && !(slot.Tested && LocalLifetimes.IsTracked(leaf.Type) && OwnedSlots.IsOwnedValue(leaf.Type)) && (!slot.Passed || LocalLifetimes.StaysWithCaller(leaf.Type, slot.Callee))))
            .Where(held.Add);
    }

    public static List<Expression> Discarded(Expression value)
    {
        return [.. Made(value, FreshLeaves.All, leaf => LocalLifetimes.IsOwed(leaf.Type))];
    }

    public static IEnumerable<Expression> LoanedBy(LocalDeclarationStatement declaration, LocalOwnership? ownership)
    {
        if(!IsLoaned(declaration, ownership))
        {
            return [];
        }

        return Rules.OwnershipAnalyzer.Selected(declaration.Initializer!).Where(leaf => LocalLifetimes.IsTracked(leaf.Type) && FreshLeaves.All(leaf));
    }

    private static bool IsLoaned(LocalDeclarationStatement declaration, LocalOwnership? ownership)
    {
        return declaration.Initializer is not null && (ownership?.IsLoan(declaration.Local) == true
            || declaration.Local.Ownership is OwnershipKind.Borrowed or OwnershipKind.Frozen);
    }

    public static List<Expression> Within(Expression root, bool discarded = false, Func<LocalVariable, bool>? yields = null)
    {
        var lent = In([root], yields: yields);
        return discarded ? [.. lent, .. Discarded(root).Where(value => !lent.Contains(value))] : lent;
    }

    public static List<Expression> Repeated(Statement statement, Func<LocalVariable, bool>? yields = null)
    {
        return In(RepeatedRoots(statement), yields: yields);
    }

    /// <summary>
    /// Whether a loop's condition or step binds a pattern variable, which lives through the body and the step
    /// (<see cref="PatternBindings.ScopeEnd"/>): a value the test holds is then released when the body and step end, never
    /// as the body begins, since the variable may name it.
    /// </summary>
    public static bool RepeatsBinding(Statement statement)
    {
        return RepeatedRoots(statement).Any(root => PatternBindings.Sites(BodyWalker.DescendantsAndSelf(root)).Count != 0);
    }

    public static IEnumerable<object> Nodes(Statement statement)
    {
        return Walked([.. Roots(statement), .. RepeatedRoots(statement)]);
    }

    public static IEnumerable<object> RepeatedNodes(Statement statement)
    {
        return Walked(RepeatedRoots(statement));
    }

    public static IEnumerable<object> Nodes(IReadOnlyList<Expression> roots)
    {
        return Walked(roots);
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
            LocalDeclarationStatement { Initializer: { } initializer } => [initializer],
            ReturnStatement { Value: { } returned } => [returned],
            TupleDeconstructionStatement deconstruction => [deconstruction.Initializer],
            ForEachStatement loop => [loop.Collection],
            WithBlockStatement scope => [scope.Value],
            IfStatement branch => Conditions(branch),
            ForStatement { Initializer: { } initializer } => Roots(initializer),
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
            InvocationExpression call when call.Method?.Name == "Inspect" => ResultTransfers.Source(call),
            _ => null,
        };
        return carrier is not null && ResultTypes.Of(carrier.Type) is not null && LocalLifetimes.IsTracked(carrier.Type)
            && carrier is not (LocalReferenceExpression or FieldReferenceExpression or MemberAccessExpression)
                ? carrier : null;
    }

    public static IEnumerable<Expression> CarriersOf(object node)
    {
        if(ResultCarrierOf(node) is { } result)
        {
            return [result];
        }

        var carriers = node switch
        {
            IsPatternExpression test => Temporaries.Of(test.Scrutinee, static _ => null).Carriers,
            SwitchExpression choice => Temporaries.Of(choice.Scrutinee, static _ => null).Carriers,
            MemberAccessExpression { Member: FieldResult, Receiver: var receiver } => Made(receiver, made => LocalOwnership.Fresh(Rules.OwnershipAnalyzer.Unwrapped(made))),
            _ => [],
        };

        return carriers.Where(carrier => ResultTypes.Of(carrier.Type) is null && ResultTransfers.Inspection(carrier.Type) is null && LocalLifetimes.IsTracked(carrier.Type));
    }

    /// <summary>
    /// What a lent value makes for itself: the whole value where it is made there, or else each arm of a selection that is,
    /// which is the caller's to hold until the lend ends; an arm that names storage stays with its holder.
    /// </summary>
    private static IEnumerable<Expression> Made(Expression value, Func<Expression, bool> fresh, Func<Expression, bool>? owed = null)
    {
        owed ??= static made => LocalLifetimes.IsTracked(made.Type);
        if(fresh(value))
        {
            return owed(value) ? [value] : Rules.OwnershipAnalyzer.Unwrapped(value) is var inner && !ReferenceEquals(inner, value) && owed(inner) ? [inner] : [];
        }

        return Rules.OwnershipAnalyzer.Unwrapped(value) is SwitchExpression or CoalesceExpression
            ? Rules.OwnershipAnalyzer.Selected(value).Where(leaf => fresh(leaf) && owed(leaf))
            : [];
    }

    private static Dictionary<object, object> ParentsOf(IReadOnlyList<Expression> roots, Statement? statement)
    {
        return statement is not null ? Rules.OwnershipAnalyzer.Parents(statement)
            : roots.SelectMany(Rules.OwnershipAnalyzer.Parents).ToDictionary(pair => pair.Key, pair => pair.Value, ReferenceEqualityComparer.Instance);
    }

    private static IEnumerable<object> Walked(IReadOnlyList<Expression> roots)
    {
        var pending = new Stack<object>(roots.Reverse());

        while(pending.Count > 0)
        {
            var node = pending.Pop();

            if(node is LambdaExpression or AsyncBlockExpression or Block)
            {
                continue;
            }

            foreach(var child in BodyWalker.ChildrenOf(node).Reverse())
            {
                pending.Push(child);
            }

            yield return node;
        }
    }

    private static List<Expression> In(IReadOnlyList<Expression> roots, Statement? statement = null, Func<LocalVariable, bool>? yields = null)
    {
        var lent = new List<Expression>();
        Dictionary<object, object>? parents = null;

        foreach(var node in Walked(roots))
        {
            if(node is ReplaceExpression replace && EndedValues.Unowned(replace, parents ??= ParentsOf(roots, statement)))
            {
                lent.Add(replace);
            }

            if(Receiver(node) is { } receiver && LocalLifetimes.IsTracked(receiver.Type))
            {
                lent.AddRange(Made(receiver, FreshLeaves.All));
            }

            lent.AddRange(Of(node).Select(found => found.Value));
            lent.AddRange(CarriersOf(node).Where(carrier => !lent.Contains(carrier)).ToList());
            lent.AddRange(Slotted(node).Where(value => !lent.Contains(value)).ToList());
            if(yields is not null)
            {
                lent.AddRange(Positions(node).SelectMany(position => ArmOwners(position, yields)).Where(value => !lent.Contains(value)).Distinct().ToList());
            }
        }

        return lent;
    }
}