using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Flow;

internal readonly record struct LendingSlot(Expression Value, bool Tested = false, bool Passed = false, object? Callee = null);

/// <summary>
/// Where a node reads a value and gives it back, so a value made there has no owner but the statement that made it
/// (<see cref="LentValues"/>). A tested slot, a pattern's scrutinee or a field read's receiver, is a linear value's plan
/// carrier (<see cref="LentValues.CarriersOf"/>); a passed slot is an argument that stays with its caller only for the kinds
/// <see cref="LocalLifetimes.StaysWithCaller"/> names. Every node kind has a row, so a kind added later is a decision made
/// here rather than a value nothing releases.
/// </summary>
internal static class LendingSlots
{
    private static readonly Dictionary<Type, Func<object, IEnumerable<LendingSlot>>> Rows = Build();

    internal static IReadOnlyCollection<Type> Kinds => Rows.Keys;

    public static IEnumerable<LendingSlot> Of(object node)
    {
        if(!Rows.TryGetValue(node.GetType(), out var row))
        {
            throw new InvalidOperationException($"ICE: LendingSlots has no row for {node.GetType().Name}, so a value made there would never be released.");
        }

        return row(node);
    }

    private static Dictionary<Type, Func<object, IEnumerable<LendingSlot>>> Build()
    {
        var table = new Dictionary<Type, Func<object, IEnumerable<LendingSlot>>>();

        void add<T>(Func<T, IEnumerable<LendingSlot>> slots)
        {
            table[typeof(T)] = node => slots((T)node);
        }

        void none<T>()
        {
            table[typeof(T)] = static _ => [];
        }

        add<BinaryExpression>(e => e.Operator is null ? [new(e.Left), new(e.Right)] : []);
        add<CompoundAssignmentExpression>(e => e.Operator is null ? [new(e.Value)] : []);
        add<ExtensionPropertyAccessExpression>(e => [new(e.Receiver)]);
        add<IndexExpression>(e => [new(e.Receiver)]);
        add<InterpolatedStringHole>(h => [new(h.Expression)]);
        add<InvocationExpression>(e => [.. LentValues.Receiver(e) is { } receiver ? [new LendingSlot(receiver)] : Array.Empty<LendingSlot>(),
            .. e.Arguments.Select(argument => new LendingSlot(argument, Passed: true, Callee: e.Method))]);
        add<IsPatternExpression>(e => [new(e.Scrutinee, Tested: true)]);
        add<MemberAccessExpression>(e => e.Member switch
        {
            FieldResult => [new(e.Receiver, Tested: true)],
            PropertyResult { Property.Modifiers.IsStatic: false } => [new(e.Receiver)],
            _ => [],
        });
        add<NewExpression>(e => e.Constructor is { } constructor ? e.Arguments.Select(argument => new LendingSlot(argument, Passed: true, Callee: constructor)) : []);
        add<SwitchExpression>(e => [new(e.Scrutinee, Tested: true)]);
        add<UnaryExpression>(e => e.Operator is null ? [new(e.Operand)] : []);
        add<ExpressionStatement>(s => [new(s.Expression)]);
        add<ForEachStatement>(s => [new(s.Collection)]);

        none<AnonymousObjectExpression>();
        none<ArrayCreationExpression>();
        none<ArrayLiteralExpression>();
        none<AsExpression>();
        none<AssignmentExpression>();
        none<AsyncBlockExpression>();
        none<AsyncExpression>();
        none<BackingFieldReferenceExpression>();
        none<CastExpression>();
        none<CloneExpression>();
        none<CoalesceExpression>();
        none<DefaultExpression>();
        none<ElementReadExpression>();
        none<ErrorExpression>();
        none<FieldReferenceExpression>();
        none<FunctionReferenceExpression>();
        none<ImplicitConversionExpression>();
        none<InterpolatedStringExpression>();
        none<InterpolatedStringText>();
        none<LambdaExpression>();
        none<LiteralExpression>();
        none<LocalReferenceExpression>();
        none<MethodGroupExpression>();
        none<MethodReferenceExpression>();
        none<NamespaceReferenceExpression>();
        none<ObjectInitializerAssignment>();
        none<PropertyReferenceExpression>();
        none<RangeExpression>();
        none<ReplaceExpression>();
        none<RegexLiteralExpression>();
        none<ResultIdentityExpression>();
        none<ResultConstructionExpression>();
        none<ResultPropagationExpression>();
        none<SpreadExpression>();
        none<StackallocExpression>();
        none<SwapExpression>();
        none<SwitchArm>();
        none<ThisExpression>();
        none<TupleLiteralExpression>();
        none<TypeLiteralExpression>();
        none<TypeReferenceExpression>();
        none<UnboundLambdaExpression>();
        none<UnboundContextualExpression>();
        none<UnresolvedExpression>();
        none<VoidLiteralExpression>();

        none<Block>();
        none<BreakStatement>();
        none<ForStatement>();
        none<IfStatement>();
        none<LocalDeclarationStatement>();
        none<LocalFunctionStatement>();
        none<ReturnStatement>();
        none<TupleDeconstructionStatement>();
        none<UnsupportedStatement>();
        none<WhileStatement>();
        none<WithBlockStatement>();

        none<CatchAllPattern>();
        none<ComparisonPattern>();
        none<ConjunctionPattern>();
        none<DisjunctionPattern>();
        none<ListPattern>();
        none<ListPatternElement>();
        none<NegatedPattern>();
        none<PropertyPattern>();
        none<PropertySubpattern>();
        none<RegexPattern>();
        none<TuplePattern>();
        none<TypeTestPattern>();

        return table;
    }
}