using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Content;

// A body walk visits the store and its target separately. Runs combines their phases for readers that consume the whole operation.
internal readonly partial record struct SourceUse(object Site, SourceAccess Access, Expression? Writer)
{
    public static SourceUse Of(object site, Expression? writer = null, bool holder = false)
    {
        var direction = writer is null ? AccessDirection.Read : SourceWrite.Access(writer);
        return new(site, SourceAccess.Of(site, direction, !holder || direction == AccessDirection.ReadWrite), writer);
    }

    public static SourceUse Child(object site, object? parent)
    {
        return parent is Expression writer && SourceWrite.IsTarget(writer, site) ? Of(site, writer) : Of(site);
    }

    public IEnumerable<SourceWrite> Writes => SourceWrite.Leaves(Site);
    public SourceWrite? Update => SourceWrite.Update(Site);
    public ReplaceExpression? Take => Site is AssignmentExpression assignment ? SourceWrite.TakeOf(assignment) : null;
    public bool WritesDirectly => Update is not null || Rearranges;
    public bool Exchanges => Take is not null || Rearranges;
    public bool Rearranges => Site is SwapExpression or ReplaceExpression;
    public IEnumerable<(Expression Target, Expression Value)> ExchangesTogether => Take is { } take && Update is { } destination
        ? [(destination.Target, destination.Value), .. SourceWrite.ExchangePairs(take)] : SourceWrite.ExchangePairs(Site);
    public AppliedOperator? Operation => AppliedOperator.Of(Site);
    public AppliedOperator? Dispatch => AppliedOperator.Dispatch(Site);
    public CallTarget? Call => Site is InvocationExpression call ? new CallTarget(call) : null;
    public bool DropsTask => Call?.Selected is { } method && TaskResult.IsDrop(method);
    public Expression? ReceiverCall => Call?.Site ?? (Access.Index is { Slice: not null } index ? (Expression)index.Site : null);
    public FunctionReferenceExpression? Deferred => Site as FunctionReferenceExpression;
    public NewExpression? Allocation => Site as NewExpression;
    public object? Constructor => Allocation is { } allocation ? ConstructionCalls.ConstructorOf(allocation) : null;
    public bool OpenConstruction => Allocation is { } allocation && ConstructionCalls.AllocatesTypeParameter(allocation);
    public DefaultExpression? OpenDefault => Site is DefaultExpression fallback && ConstructionCalls.DefaultsTypeParameter(fallback) ? fallback : null;
    public ObjectInitializerAssignment? Entry => Site is ObjectInitializerAssignment { IsTargetFailed: false } entry ? entry : null;
    public Method? Add => (Site as ObjectInitializerAssignment)?.Add;
    public Property? Initialized => Entry is { } entry ? AccessorSlot.Initialized(entry) : null;
    public IterationCalls? Iteration => Site is ForEachStatement loop ? new IterationCalls(loop) : null;
    public CloneExpression? Copy => Site as CloneExpression;
    public BinaryExpression? Comparison => Site is BinaryExpression binary && ElementComparisons.IsAnonymous(binary) ? binary : null;
    public IEnumerable<Expression> Formatting => FormattingCalls.Sites(Site);
    public IEnumerable<Trigger> Triggers => InitializationCalls.TriggeredBy(Site);
    public ListPattern? List => Site as ListPattern;
    public Property? Tested => Site is PropertySubpattern part ? PatternCalls.GetterOf(part) : null;
    public IEnumerable<object> PatternMembers => List is { } list ? PatternCalls.Of(list) : [];

    public IEnumerable<(Pattern Pattern, Expression Scrutinee)> Tests()
    {
        return Site switch
        {
            IsPatternExpression test => [(test.Pattern, test.Scrutinee)],
            SwitchExpression choice => choice.Arms.Select(arm => (arm.Pattern, choice.Scrutinee)),
            _ => [],
        };
    }

    public IEnumerable<(IMistType Type, Method? Method)> Copies(FlowGraphs graphs, CloneDerivation clones)
    {
        return Copy is { } clone ? CopyCalls.Targets(graphs, clone, clones) : [];
    }

    public IReadOnlyList<Method>? Comparisons(out IMistType? element)
    {
        element = null;
        return Call is { } call ? ElementComparisons.Of(call.Site, out element)
            : Comparison is { } comparison ? ElementComparisons.OfAnonymous(comparison) : [];
    }

    public IEnumerable<MemberRun> Runs(FlowContent content)
    {
        return content.RunsAt(this);
    }
}