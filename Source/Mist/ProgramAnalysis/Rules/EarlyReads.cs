using System.Collections.Immutable;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// The places a constructor lets other code read nested tuple storage it still owes: a use of <c>this</c>, a call on it, or
/// a function capturing the storage. Each is refused only when an element inside a nested tuple then completes the storage;
/// a later write of the whole storage, or of every outermost element, excuses it, as it does for storage of any other type.
/// </summary>
internal sealed class EarlyReads
{
    private readonly AnalysisContext context;
    private readonly StorageElements elements;
    private readonly bool isStatic;
    private readonly Func<Expression, (object? Part, object? Member)> locate;
    private readonly HashSet<object> receivers;
    private readonly Dictionary<Method, FlowGraph> functions = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<object, List<Exposure>> exposures = new(ReferenceEqualityComparer.Instance);

    public EarlyReads(
        AnalysisContext context, StorageElements elements, Constructor constructor, FlowGraph graph,
        Func<Expression, (object? Part, object? Member)> locate)
    {
        this.context = context;
        this.elements = elements;
        this.locate = locate;
        isStatic = constructor.Modifiers.IsStatic;
        receivers = BodyWalker.DescendantsAndSelf(constructor.Body!).OfType<MemberAccessExpression>()
            .Select(access => access.Receiver).OfType<ThisExpression>().ToHashSet<object>(ReferenceEqualityComparer.Instance);
        AddFunctions(graph);

        foreach(var step in graph.Blocks.SelectMany(block => block.Steps).Where(IsRead))
        {
            if(exposures.ContainsKey(step.Node))
            {
                continue;
            }

            var reads = new Reads();
            Collect(step, graph, reads, isInside: false);
            var exposed = elements.Nested.Select(member => new Exposure(member, [.. elements.Whole(member).Where(reads.Parts.Contains)]))
                .Where(exposure => exposure.Needed.Count > 0).ToList();
            if(exposed.Count > 0)
            {
                exposures[step.Node] = exposed;
            }
        }
    }

    public IEnumerable<object> Excused => exposures.Values.SelectMany(exposed => exposed);

    public ImmutableHashSet<object> Reached(ImmutableHashSet<object> state, FlowStep step)
    {
        return IsRead(step) && exposures.TryGetValue(step.Node, out var exposed)
            ? state.Except(exposed.Where(exposure => !exposure.Needed.All(state.Contains)))
            : state;
    }

    public ImmutableHashSet<object> Stored(ImmutableHashSet<object> state)
    {
        return state.Union(exposures.Values.SelectMany(exposed => exposed).Where(exposure => elements.HasEveryOutermost(exposure.Member, state)));
    }

    public IEnumerable<(Expression Site, object Member)> Refused(ImmutableHashSet<object> atExit)
    {
        return exposures.SelectMany(entry => entry.Value
            .Where(exposure => atExit.Contains(exposure.Member) && !atExit.Contains(exposure))
            .Select(exposure => ((Expression)entry.Key, exposure.Member)));
    }

    private static bool IsRead(FlowStep step)
    {
        return step is { IsStorageReceiver: false, Kind: FlowStepKind.Evaluate or FlowStepKind.Run, Node: Expression };
    }

    private void Collect(FlowStep step, FlowGraph graph, Reads reads, bool isInside)
    {
        if(isInside)
        {
            AddPart((Expression)step.Node, reads);
        }

        switch(step.Node)
        {
            case LambdaExpression or AsyncBlockExpression when graph.Nested.TryGetValue(step.Node, out var nested):
                Collect(nested, reads);
                break;

            case InvocationExpression or FunctionReferenceExpression when LocalFunctionReads.Entered(step.Node) is { } function:
                if(functions.TryGetValue(function, out var body))
                {
                    Collect(body, reads);
                }

                break;

            case ThisExpression when !receivers.Contains(step.Node):
                AddAll(reads);
                break;

            case InvocationExpression { Method: { } method } call:
                Enter(method, call.Receiver is MethodReferenceExpression or MemberAccessExpression { Receiver: ThisExpression }, reads);
                break;

            case FunctionReferenceExpression reference:
                Enter(reference.Method, reference.Receiver is null, reads);
                break;

            case NewExpression { Constructor: { } created }:
                Enter(created, isOnThis: false, reads);
                break;

            case AssignmentExpression assignment:
                CollectTarget(assignment.Target, reads, isRead: false, isInside);
                break;

            case CompoundAssignmentExpression compound:
                CollectTarget(compound.Target, reads, isRead: true, isInside);
                break;

            case SwapExpression or ReplaceExpression:
                foreach(var written in Exchanges.Written(step.Node))
                {
                    CollectTarget(written, reads, isRead: true, isInside);
                }

                break;

            case PropertyReferenceExpression or MemberAccessExpression:
                EnterAccessor((Expression)step.Node, property => property.Getter, reads);
                break;
        }
    }

    private void Collect(FlowGraph graph, Reads reads)
    {
        if(!reads.Entered.Add(graph))
        {
            return;
        }

        foreach(var step in graph.Blocks.SelectMany(block => block.Steps).Where(IsRead))
        {
            Collect(step, graph, reads, isInside: true);
        }
    }

    private void CollectTarget(Expression target, Reads reads, bool isRead, bool isInside)
    {
        if(target is TupleLiteralExpression tuple)
        {
            foreach(var element in tuple.Elements)
            {
                CollectTarget(element, reads, isRead, isInside);
            }

            return;
        }

        EnterAccessor(target, property => property.Setter, reads);
        if(!isRead)
        {
            return;
        }

        EnterAccessor(target, property => property.Getter, reads);
        if(target is ThisExpression)
        {
            AddAll(reads);
        }
        else if(isInside)
        {
            AddPart(target, reads);
        }
    }

    private void EnterAccessor(Expression access, Func<Property, PropertyAccessor?> select, Reads reads)
    {
        var (property, isOnThis) = access switch
        {
            PropertyReferenceExpression reference => (reference.Property, true),
            MemberAccessExpression { Member: PropertyResult result } member => (result.Property, member.Receiver is ThisExpression),
            _ => (null, false),
        };
        if(property is null || select(property) is not { IsAuto: false } accessor)
        {
            return;
        }

        if(isStatic)
        {
            EnterBody((object?)accessor.Body ?? accessor.ExpressionBody, reads);
        }
        else if(isOnThis && !property.Modifiers.IsStatic)
        {
            AddAll(reads);
        }
    }

    private void Enter(Method method, bool isOnThis, Reads reads)
    {
        if(isStatic)
        {
            EnterBody((method.SourceDeclaration ?? method).Body, reads);
        }
        else if(isOnThis && !method.Modifiers.IsStatic)
        {
            AddAll(reads);
        }
    }

    private void EnterBody(object? body, Reads reads)
    {
        if(body is not null)
        {
            var graph = context.GraphOf(body);
            AddFunctions(graph);
            Collect(graph, reads);
        }
    }

    private void AddFunctions(FlowGraph graph)
    {
        foreach(var (function, body) in LocalFunctionReads.Functions(graph))
        {
            functions[function.Function] = body;
        }
    }

    private void AddPart(Expression access, Reads reads)
    {
        if(locate(access) is { Part: { } part, Member: { } member } && elements.Nested.Contains(member))
        {
            reads.Parts.UnionWith(elements.Whole(part));
        }
    }

    private void AddAll(Reads reads)
    {
        if(!isStatic)
        {
            reads.Parts.UnionWith(elements.Nested.SelectMany(elements.Whole));
        }
    }

    private sealed class Exposure(object member, IReadOnlyList<object> needed)
    {
        public object Member { get; } = member;

        public IReadOnlyList<object> Needed { get; } = needed;
    }

    private sealed class Reads
    {
        public HashSet<object> Parts { get; } = new(ReferenceEqualityComparer.Instance);

        public HashSet<object> Entered { get; } = new(ReferenceEqualityComparer.Instance);
    }
}