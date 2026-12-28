using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis;

/// <summary>
/// Reflection can lose child properties in the trimmed CLI, silently skipping subtrees that
/// untrimmed tests cover. A node-type table lets BodyWalkerCoverageTest require every concrete
/// model kind; unknown kinds throw rather than escape analysis.
/// A refined type test excludes its alias's predicate: walking it at each use duplicates
/// analysis and diagnostics for the same declaration.
/// </summary>
internal static class BodyWalker
{
    private static readonly Dictionary<Type, Func<object, object?[]>> Children = Build();

    internal static IReadOnlyCollection<Type> Kinds => Children.Keys;

    public static IEnumerable<object> ChildrenOf(object node)
    {
        return Slots(node).OfType<object>();
    }

    private static object?[] Slots(object node)
    {
        if(!Children.TryGetValue(node.GetType(), out var children))
        {
            throw new InvalidOperationException(
                $"ICE: BodyWalker has no row for {node.GetType().Name}, so nothing beneath it would be analysed.");
        }

        return children(node);
    }

    public static object? ScopeBody(object root)
    {
        return root switch
        {
            LambdaExpression lambda => (object?)lambda.Body ?? lambda.Result,
            LocalFunctionStatement function => function.Body,
            _ => root,
        };
    }

    public static object? NestedScope(object node)
    {
        return node switch
        {
            LambdaExpression or LocalFunctionStatement => node,
            AsyncBlockExpression block => block.Body,
            _ => null,
        };
    }

    public static IEnumerable<object> ScopeNodes(object start)
    {
        return DescendantsAndSelf(start, false, static (_, state) => state, withinScope: true).Select(entry => entry.Node);
    }

    public static IEnumerable<object> DescendantsAndSelf(object root)
    {
        return DescendantsAndSelf(root, false, static (_, state) => state).Select(entry => entry.Node);
    }

    public static IEnumerable<(object Node, T State)> DescendantsAndSelf<T>(object root, T initial, Func<object, T, T> enter, bool withinScope = false)
    {
        var pending = new Stack<(object Node, T State)>();
        pending.Push((root, initial));

        while(pending.TryPop(out var next))
        {
            var state = enter(next.Node, next.State);
            yield return (next.Node, state);

            if(withinScope && NestedScope(next.Node) is not null)
            {
                continue;
            }

            var children = Slots(next.Node);

            for(var index = children.Length - 1; index >= 0; index--)
            {
                if(children[index] is { } child)
                {
                    pending.Push((child, state));
                }
            }
        }
    }

    public static IEnumerable<ReturnStatement> RefReturns(object node)
    {
        return Returns(node).Where(returned => returned is { IsRef: true, Value: not null });
    }

    public static IEnumerable<Expression> Returned(object node, bool byReference)
    {
        return Returns(node).Where(returned => returned.Value is not null && returned.IsRef == byReference).Select(returned => returned.Value!);
    }

    public static IEnumerable<ReturnStatement> Returns(object node)
    {
        return node switch
        {
            ReturnStatement returned => [returned],
            LocalFunctionStatement or LambdaExpression or AsyncBlockExpression => [],
            _ => ChildrenOf(node).SelectMany(Returns),
        };
    }

    private static Dictionary<Type, Func<object, object?[]>> Build()
    {
        var table = new Dictionary<Type, Func<object, object?[]>>();

        void add<T>(Func<T, object?[]> children)
        {
            table[typeof(T)] = node => children((T)node);
        }

        add<AnonymousObjectExpression>(e => [.. e.Values]);
        add<ArrayCreationExpression>(e => [.. Written(e.Captures, e.Size), e.Size]);
        add<ArrayLiteralExpression>(e => [.. e.Elements]);
        add<AsExpression>(e => [.. Written(e.Captures), e.Operand]);
        add<AssignmentExpression>(e => [e.Target, e.Value]);
        add<AsyncBlockExpression>(e => [e.Body]);
        add<AsyncExpression>(e => [e.Operand]);
        add<BackingFieldReferenceExpression>(_ => []);
        add<BinaryExpression>(e => [e.Left, e.Right]);
        add<CastExpression>(e => [.. Written(e.Captures), e.Operand]);
        add<CloneExpression>(e => [e.Source]);
        add<CoalesceExpression>(e => [e.Left, e.Right]);
        add<CompoundAssignmentExpression>(e => ReferenceEquals(e.Target, e.TargetRead) ? [e.Target, e.Value] : [e.Target, e.TargetRead, e.Value]);
        add<DefaultExpression>(e => [.. Written(e.Captures)]);
        add<ElementReadExpression>(_ => []);
        add<ErrorExpression>(e => [.. e.Children]);
        add<ExtensionPropertyAccessExpression>(e => [e.Receiver]);
        add<FieldReferenceExpression>(_ => []);
        add<FlagChangeExpression>(e => [e.Flags, e.On]);
        add<FlagReadExpression>(e => [e.Receiver, e.Flags]);
        add<FlagsLiteralExpression>(e => [.. e.Elements]);
        add<FunctionReferenceExpression>(e => [.. Written(e.Captures), e.Receiver]);
        add<ImplicitConversionExpression>(e => [e.Operand]);
        add<IndexExpression>(e => [.. Written(e.Captures), e.Receiver, .. e.Operands]);
        add<InterpolatedStringExpression>(e => [.. e.Parts]);
        add<InterpolatedStringText>(_ => []);
        add<InterpolatedStringHole>(h => [h.Expression]);
        add<InvocationExpression>(e => e.Captures.Count == 0 ? [e.Receiver, .. EmptySpread.InOrder(e.Arguments, e.EmptySpreads)] : [.. Unpassed(e), e.Receiver, .. EmptySpread.InOrder(e.Arguments, e.EmptySpreads)]);
        add<IsPatternExpression>(e => [e.Scrutinee, e.Pattern]);
        add<LambdaExpression>(e => [e.Result, e.Body]);
        add<LiteralExpression>(_ => []);
        add<LocalReferenceExpression>(_ => []);
        add<MemberAccessExpression>(e => [.. Written(e.Captures), e.Receiver]);
        add<MethodGroupExpression>(e => [e.Receiver]);
        add<MethodReferenceExpression>(_ => []);
        add<NamespaceReferenceExpression>(_ => []);
        add<NewExpression>(e => [.. Written(e.Captures), .. EmptySpread.InOrder(e.Arguments, e.EmptySpreads), .. e.Initializer]);
        add<ObjectInitializerAssignment>(a => [a.Value]);
        add<PropertyReferenceExpression>(_ => []);
        add<RangeExpression>(e => [e.Start, e.End]);
        add<ReplaceExpression>(e => [e.Slot, e.Value]);
        add<RegexLiteralExpression>(_ => []);
        add<ResultIdentityExpression>(e => [e.Operand]);
        add<ResultConstructionExpression>(e => [e.Payload]);
        add<ResultPropagationExpression>(e => [e.Operand, e.FailureReturn]);
        add<SpreadExpression>(e => [e.Operand]);
        add<SpreadSourceExpression>(e => [e.Operand]);
        add<SpreadSourceReadExpression>(_ => []);
        add<StackallocExpression>(e => [.. Written(e.Captures, e.Size), e.Size]);
        add<SwapExpression>(e => [e.Left, e.Right]);
        add<SwitchExpression>(e => [e.Scrutinee, .. e.Arms]);
        add<SwitchArm>(a => [a.Pattern, a.Guard, a.Result]);
        add<ThisExpression>(_ => []);
        add<TupleLiteralExpression>(e => [.. e.Elements]);
        add<TypeLiteralExpression>(_ => []);
        add<TypeReferenceExpression>(_ => []);
        add<UnaryExpression>(e => [e.Operand]);
        add<UnboundLambdaExpression>(_ => []);
        add<UnboundContextualExpression>(_ => []);
        add<UnresolvedExpression>(_ => []);
        add<VoidLiteralExpression>(_ => []);

        add<Block>(b => [.. b.Statements]);
        add<BreakStatement>(_ => []);
        add<ExpressionStatement>(s => [s.Expression]);
        add<ForEachStatement>(s => [.. Written(s.Captures), s.Collection, s.ElementConversion, s.Body]);
        add<ForStatement>(s => [s.Initializer, s.Condition, s.Iterator, s.Body]);
        add<IfStatement>(s => [s.Condition, s.ThenBranch, s.ElseBranch]);
        add<LocalDeclarationStatement>(s => [.. Written(s.Captures), s.Initializer]);
        add<LocalFunctionStatement>(s => [s.Body]);
        add<RefRebindStatement>(s => [s.Target, s.Source]);
        add<ReturnStatement>(s => [s.Value]);
        add<TupleDeconstructionStatement>(s => [.. Written(s.Captures), s.Initializer, .. s.ElementConversions]);
        add<UnsupportedStatement>(_ => []);
        add<WhileStatement>(s => [s.Condition, s.Body]);
        add<WithBlockStatement>(s => [.. Written(s.Captures), s.Value, s.Body]);

        add<CatchAllPattern>(_ => []);
        add<ComparisonPattern>(p => [p.Bound]);
        add<ConjunctionPattern>(p => [.. p.Operands]);
        add<DisjunctionPattern>(p => [.. p.Operands]);
        add<ListPattern>(p => [.. p.Elements]);
        add<ListPatternElement>(e => [e.Subpattern]);
        add<NegatedPattern>(p => [p.Operand]);
        add<PropertyPattern>(p => [p.TypeTest, .. p.Subpatterns]);
        add<PropertySubpattern>(s => [s.Pattern]);
        add<RegexPattern>(_ => []);
        add<TuplePattern>(p => [.. p.Elements]);
        add<TypeTestPattern>(p => [.. Written(p.Captures)]);

        return table;
    }

    private static Expression[] Written(IReadOnlyList<SlotCapture> captures)
    {
        return captures.Count == 0 ? [] : [.. captures.Select(capture => capture.Initializer)];
    }

    private static Expression[] Written(IReadOnlyList<SlotCapture> captures, Expression size)
    {
        return Array.FindAll(Written(captures), initializer => !ReferenceEquals(initializer, size));
    }

    private static Expression[] Unpassed(InvocationExpression call)
    {
        return Array.FindAll(Written(call.Captures), initializer => !call.Arguments.Any(argument => ReferenceEquals(argument, initializer)));
    }
}