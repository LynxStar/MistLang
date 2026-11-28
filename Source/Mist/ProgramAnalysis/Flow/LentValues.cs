using Mist.ProgramModel.Construction.Binding;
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
                foreach(var made in Made(arguments[i], FreshLeaves.All))
                {
                    yield return (made, parameters[i]);
                }
            }
        }
    }

    public static Expression? Receiver(object node)
    {
        if(node is MemberAccessExpression { Member: PropertyResult { Property.Modifiers.IsStatic: false }, IsConditional: false, Receiver: var read }
            && (FreshLeaves.All(read) || Made(read, FreshLeaves.All).Any()))
        {
            return read;
        }

        return node is InvocationExpression { Method: { Modifiers.IsStatic: false } callee, Receiver: MemberAccessExpression { IsConditional: false, Receiver: var receiver } } invocation
            && callee is not { Name: "Drop", ParametersList.Count: 0 } && (FreshLeaves.All(receiver) || Made(receiver, FreshLeaves.All).Any()) && !ReferenceEquals(ResultCarrierOf(node), receiver)
            && !LocalLifetimes.ConsumesReceiver(invocation)
                ? receiver
                : null;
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
        return node is InvocationExpression { Method: { } callee } && Receiver(node) is { } receiver && !LocalLifetimes.IsTracked(receiver.Type)
            && StructReceivers.ByLocation(callee)
                ? located.Prepend(receiver)
                : located;
    }

    public static List<Expression> Once(Statement statement, LocalOwnership? ownership = null)
    {
        return statement is LocalDeclarationStatement declaration
            ? [.. In(Roots(statement), statement), .. LoanedBy(declaration, ownership)]
            : In(Roots(statement), statement);
    }

    public static IEnumerable<Expression> LoanedBy(LocalDeclarationStatement declaration, LocalOwnership? ownership)
    {
        if(declaration.Initializer is not { } value || !(ownership?.IsLoan(declaration.Local) == true
            || declaration.Local.Ownership is OwnershipKind.Borrowed or OwnershipKind.Frozen))
        {
            return [];
        }

        return Rules.OwnershipAnalyzer.Selected(value).Where(leaf => LocalLifetimes.IsTracked(leaf.Type) && FreshLeaves.All(leaf));
    }

    public static List<Expression> Within(Expression root)
    {
        return In([root]);
    }

    public static List<Expression> Repeated(Statement statement)
    {
        return In(RepeatedRoots(statement));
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
    private static IEnumerable<Expression> Made(Expression value, Func<Expression, bool> fresh)
    {
        if(fresh(value))
        {
            return LocalLifetimes.IsTracked(value.Type) ? [value] : [];
        }

        return Rules.OwnershipAnalyzer.Unwrapped(value) is SwitchExpression or CoalesceExpression
            ? Rules.OwnershipAnalyzer.Selected(value).Where(leaf => fresh(leaf) && LocalLifetimes.IsTracked(leaf.Type))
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

    private static List<Expression> In(IReadOnlyList<Expression> roots, Statement? statement = null)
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
        }

        return lent;
    }
}