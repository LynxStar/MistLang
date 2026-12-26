using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Flow;

internal enum Evaluated
{
    Fixed,
    Named,
    Computed,
    Runs,
}

/// <summary>
/// What evaluating one node does by itself, each node beneath it having an answer of its own. Fixed is the same value
/// whenever it is evaluated; Named is a local or <c>this</c>, the same until that name is written; Computed reads storage
/// or combines its parts and runs nothing; Runs enters a body the program can observe: a call, an accessor that does not
/// own its storage, an operator or conversion the language does not supply, a <c>ToString</c> reached by formatting, an
/// initializer that can throw, a dropped value. A test and a switch answer for their patterns, which are matched within
/// their step. The answer is a table so that a kind with no row throws and EvaluationsCoverageTest fails: a new kind cannot
/// take an answer nobody chose for it. A static initializer started by a first read is not counted.
/// </summary>
internal static class Evaluations
{
    private static readonly Dictionary<Type, Func<object, Evaluated>> Rows = Build();

    internal static IReadOnlyCollection<Type> Kinds => Rows.Keys;

    public static Evaluated Of(object node)
    {
        if(!Rows.TryGetValue(node.GetType(), out var row))
        {
            throw new InvalidOperationException($"ICE: Evaluations has no row for {node.GetType().Name}, so nothing says whether evaluating it runs code.");
        }

        return row(node);
    }

    public static bool RunsCode(object node)
    {
        return Of(node) == Evaluated.Runs;
    }

    public static bool RunsCodeWithin(object? root)
    {
        return root is not null && BodyWalker.DescendantsAndSelf(root).Any(RunsCode);
    }

    public static bool IsFixed(Expression expression)
    {
        return Of(expression) == Evaluated.Fixed || ConstantConversion.IntegerConstant(expression) is not null;
    }

    public static bool StaysTheSame(Expression expression)
    {
        return Of(expression) == Evaluated.Named || IsFixed(expression);
    }

    public static bool Runs(object? member)
    {
        return member switch
        {
            null => false,
            Property property => !property.IsSupplied && !(StableMembers.OwnsItsStorage(property) && property.Setter is null or { IsAuto: true }),
            Indexer indexer => !indexer.IsSupplied,
            Method method => !method.IsSupplied,
            _ => throw new InvalidOperationException($"ICE: Evaluations does not know whether a {member.GetType().Name} runs code."),
        };
    }

    private static bool Formats(object node)
    {
        return FormattingCallbacks.Sites(node).Any(formatted => !PurityJudge.FormatsByType(formatted.Type)
            || new FormattingCallbacks().DirectFormatters(formatted.Type).Any());
    }

    private static Evaluated Runs(bool runs)
    {
        return runs ? Evaluated.Runs : Evaluated.Computed;
    }

    private static Dictionary<Type, Func<object, Evaluated>> Build()
    {
        var table = new Dictionary<Type, Func<object, Evaluated>>();

        void add<T>(Func<T, Evaluated> row)
        {
            table[typeof(T)] = node => row((T)node);
        }

        void runs<T>(Func<T, bool> row)
        {
            table[typeof(T)] = node => Runs(row((T)node));
        }

        void always<T>(Evaluated answer)
        {
            table[typeof(T)] = _ => answer;
        }

        always<AnonymousObjectExpression>(Evaluated.Computed);
        runs<ArrayCreationExpression>(e => StatementExits.DefaultLeaves(e.ElementType));
        always<ArrayLiteralExpression>(Evaluated.Computed);
        runs<AsExpression>(e => RunsCodeWithin(e.Refinement));
        runs<AssignmentExpression>(e => LocalLifetimes.IsTracked(e.Target.Type));
        always<AsyncBlockExpression>(Evaluated.Runs);
        runs<AsyncExpression>(e => e.IsLift);
        always<BackingFieldReferenceExpression>(Evaluated.Computed);
        runs<BinaryExpression>(e => Runs(e.Operator) || e.AmbiguousOperators.Count > 0 || Formats(e));
        runs<CastExpression>(e => Runs(e.Operator) || e.LookupParameterType is not null || e.AmbiguousOperators.Count > 0);
        runs<CloneExpression>(e => PurityJudge.CloneOf(e.Type) is not null);
        always<CoalesceExpression>(Evaluated.Computed);
        runs<CompoundAssignmentExpression>(e => Runs(e.Operator) || e.AmbiguousOperators.Count > 0 || Formats(e) || LocalLifetimes.IsTracked(e.Target.Type));
        add<DefaultExpression>(e => StatementExits.DefaultLeaves(e.Type) ? Evaluated.Runs : e.Captures.Count == 0 ? Evaluated.Fixed : Evaluated.Computed);
        always<ElementReadExpression>(Evaluated.Computed);
        always<ErrorExpression>(Evaluated.Computed);
        always<ExtensionPropertyAccessExpression>(Evaluated.Runs);
        always<FieldReferenceExpression>(Evaluated.Computed);
        always<FlagChangeExpression>(Evaluated.Computed);
        always<FlagReadExpression>(Evaluated.Computed);
        always<FlagsLiteralExpression>(Evaluated.Computed);
        add<FunctionReferenceExpression>(e => e is { Receiver: null, Captures.Count: 0 } ? Evaluated.Fixed : Evaluated.Computed);
        runs<ImplicitConversionExpression>(e => Runs(e.Operator) || e.AmbiguousOperators.Count > 0);
        runs<IndexExpression>(e => Runs(e.Indexer) || Runs(e.FromEnd?.Indexer) || Runs(e.FromEnd?.Count)
            || Runs(e.Slice?.Count) || Runs(e.Slice?.Indexer) || Runs(e.Slice?.Method));
        runs<InterpolatedStringExpression>(Formats);
        always<InterpolatedStringText>(Evaluated.Computed);
        always<InterpolatedStringHole>(Evaluated.Computed);
        always<InvocationExpression>(Evaluated.Runs);
        runs<IsPatternExpression>(e => RunsCodeWithin(e.Pattern));
        always<LambdaExpression>(Evaluated.Fixed);
        always<LiteralExpression>(Evaluated.Fixed);
        always<LocalReferenceExpression>(Evaluated.Named);
        runs<MemberAccessExpression>(e => e.Member is PropertyResult found && Runs(found.Property));
        always<MethodGroupExpression>(Evaluated.Computed);
        always<MethodReferenceExpression>(Evaluated.Computed);
        always<NamespaceReferenceExpression>(Evaluated.Fixed);
        always<NewExpression>(Evaluated.Runs);
        runs<ObjectInitializerAssignment>(e => Runs(e.Add) || (e.Member is PropertyResult found && Runs(found.Property)));
        runs<PropertyReferenceExpression>(e => Runs(e.Property));
        always<RangeExpression>(Evaluated.Computed);
        always<ReplaceExpression>(Evaluated.Computed);
        always<RegexLiteralExpression>(Evaluated.Fixed);
        always<ResultIdentityExpression>(Evaluated.Computed);
        always<ResultConstructionExpression>(Evaluated.Computed);
        always<ResultPropagationExpression>(Evaluated.Computed);
        runs<SpreadExpression>(e => e.Operand.Type is not ITupleType && !Lengths.IsSized(e.Operand.Type));
        always<SpreadSourceExpression>(Evaluated.Computed);
        always<SpreadSourceReadExpression>(Evaluated.Fixed);
        runs<StackallocExpression>(e => StatementExits.DefaultLeaves(e.ElementType));
        always<SwapExpression>(Evaluated.Computed);
        runs<SwitchExpression>(e => e.Arms.Any(arm => RunsCodeWithin(arm.Pattern)));
        always<SwitchArm>(Evaluated.Computed);
        always<ThisExpression>(Evaluated.Named);
        always<TupleLiteralExpression>(Evaluated.Computed);
        always<TypeLiteralExpression>(Evaluated.Fixed);
        always<TypeReferenceExpression>(Evaluated.Fixed);
        runs<UnaryExpression>(e => Runs(e.Operator) || e.AmbiguousOperators.Count > 0);
        always<UnboundLambdaExpression>(Evaluated.Computed);
        always<UnboundContextualExpression>(Evaluated.Computed);
        always<UnresolvedExpression>(Evaluated.Computed);
        always<VoidLiteralExpression>(Evaluated.Fixed);

        always<Block>(Evaluated.Computed);
        always<BreakStatement>(Evaluated.Computed);
        always<ExpressionStatement>(Evaluated.Computed);
        runs<ForEachStatement>(s => Runs(s.GetEnumerator) || Runs(s.MoveNext) || Runs(s.Current));
        always<ForStatement>(Evaluated.Computed);
        always<IfStatement>(Evaluated.Computed);
        always<LocalDeclarationStatement>(Evaluated.Computed);
        always<LocalFunctionStatement>(Evaluated.Computed);
        always<RefRebindStatement>(Evaluated.Computed);
        always<ReturnStatement>(Evaluated.Computed);
        always<TupleDeconstructionStatement>(Evaluated.Computed);
        always<UnsupportedStatement>(Evaluated.Computed);
        always<WhileStatement>(Evaluated.Computed);
        always<WithBlockStatement>(Evaluated.Computed);

        always<CatchAllPattern>(Evaluated.Computed);
        always<ComparisonPattern>(Evaluated.Computed);
        always<ConjunctionPattern>(Evaluated.Computed);
        always<DisjunctionPattern>(Evaluated.Computed);
        runs<ListPattern>(p => PatternCalls.Of(p).Any(Runs));
        always<ListPatternElement>(Evaluated.Computed);
        always<NegatedPattern>(Evaluated.Computed);
        always<PropertyPattern>(Evaluated.Computed);
        runs<PropertySubpattern>(s => Runs(PatternCalls.GetterOf(s)));
        always<RegexPattern>(Evaluated.Computed);
        always<TuplePattern>(Evaluated.Computed);
        runs<TypeTestPattern>(p => RunsCodeWithin(p.Refinement));

        return table;
    }
}