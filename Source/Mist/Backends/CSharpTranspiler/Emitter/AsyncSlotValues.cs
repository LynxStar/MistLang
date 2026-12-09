using System.Collections.Immutable;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal sealed class AsyncSlotValues
{
    private readonly Dictionary<LocalVariable, List<Expression?>> writes = [];
    private readonly Dictionary<LocalReferenceExpression, List<Expression?>> reaching = [];

    public AsyncSlotValues(object root, IReadOnlyList<object> nodes, HashSet<Parameter> parameters)
    {
        foreach(var declaration in nodes.OfType<LocalDeclarationStatement>())
        {
            if(!declaration.Local.IsRef && Erased(declaration.Local.Type))
            {
                writes[declaration.Local] = declaration.Initializer is { } initial ? [initial] : [];
            }
        }

        foreach(var reference in nodes.OfType<LocalReferenceExpression>())
        {
            if(reference.Local.Parameter is { } parameter && parameters.Contains(parameter))
            {
                _ = writes.TryAdd(reference.Local, [null]);
            }
        }

        if(writes.Count == 0)
        {
            return;
        }

        foreach(var local in IndirectWrites(nodes))
        {
            _ = writes.Remove(local);
        }

        foreach(var assignment in nodes.OfType<AssignmentExpression>())
        {
            if(assignment.Target is LocalReferenceExpression target && writes.TryGetValue(target.Local, out var values))
            {
                values.Add(assignment.Value);
            }
        }

        if(writes.Values.Any(values => values.Count > 1))
        {
            var captured = UnseenWrites.Of(root);
            var lattice = new ReachingWrites(writes.Keys.Where(local => !captured.Contains(local)).ToHashSet());
            Read(FlowGraphs.Shared.GraphOf(root), lattice, lattice.Locals.Where(local => local.Parameter is not null));
        }
    }

    public static IEnumerable<LocalVariable> IndirectWrites(IReadOnlyList<object> nodes)
    {
        return UnseenWrites.CapturedWrites([], nodes.Where(node => node is not AssignmentExpression).ToList()).OfType<LocalVariable>()
            .Concat(nodes.OfType<AssignmentExpression>().Where(assignment => assignment.Target is TupleLiteralExpression).SelectMany(Deconstructions.Pairs)
                .Select(pair => pair.Target).OfType<LocalReferenceExpression>().Select(reference => reference.Local));
    }

    public bool TracksWrite(object node)
    {
        return node switch
        {
            LocalDeclarationStatement local => writes.ContainsKey(local.Local),
            AssignmentExpression { Target: LocalReferenceExpression target } => writes.ContainsKey(target.Local),
            _ => false,
        };
    }

    public IEnumerable<AsyncSlotValue> Sources(Expression value, bool beforeNarrowing = false)
    {
        var pending = new Stack<Expression>();
        var visited = new HashSet<Expression>();
        pending.Push(value);
        while(pending.TryPop(out var item))
        {
            if(!visited.Add(item))
            {
                continue;
            }

            switch(item)
            {
                case LocalReferenceExpression { IsNarrowed: true } narrowed when !beforeNarrowing || !ReferenceEquals(narrowed, value):
                    yield return new AsyncSlotValue(narrowed.Type);
                    break;
                case LocalReferenceExpression reference when writes.TryGetValue(reference.Local, out var all):
                    foreach(var write in reaching.GetValueOrDefault(reference) ?? all)
                    {
                        if(write is null)
                        {
                            yield return new AsyncSlotValue(reference.Local.Type, reference.Local.Parameter);
                        }
                        else
                        {
                            pending.Push(write);
                        }
                    }

                    break;
                case LocalReferenceExpression reference:
                    yield return new AsyncSlotValue(reference.Local.Type);
                    break;
                case ImplicitConversionExpression { Operator: null } convert when Erased(convert.TargetType):
                    pending.Push(convert.Operand);
                    break;
                case CastExpression { Operator: null } cast when Erased(cast.TargetType):
                    pending.Push(cast.Operand);
                    break;
                case AsExpression cast when Erased(cast.TargetType):
                    pending.Push(cast.Operand);
                    break;
                case AssignmentExpression { IsCoalescing: false } assign when Erased(assign.Type):
                    pending.Push(assign.Value);
                    break;
                default:
                    yield return new AsyncSlotValue(item.Type);
                    break;
            }
        }
    }

    public static bool Erased(IMistType type)
    {
        return type is UnknownType || type.FullyQualifiedName is "System.Object" or "System.ValueType";
    }

    private void Read(FlowGraph graph, ReachingWrites lattice, IEnumerable<LocalVariable> parameters)
    {
        var incoming = parameters.Select(local => new Write(local, null)).ToImmutableHashSet();
        FlowSolution<ImmutableHashSet<Write>>.Solve(graph, lattice, incoming).Replay((state, step) =>
        {
            if(step is { Kind: FlowStepKind.Evaluate, Node: LocalReferenceExpression reference } && lattice.Locals.Contains(reference.Local))
            {
                var values = state.Where(write => ReferenceEquals(write.Local, reference.Local)).Select(write => write.Value).ToList();
                if(values.Count > 0)
                {
                    reaching[reference] = values;
                }
            }
        });

        foreach(var (boundary, nested) in graph.Nested)
        {
            var introduced = boundary is LocalFunctionStatement function ? function.Parameters.Where(lattice.Locals.Contains) : [];
            Read(nested, lattice, introduced);
        }
    }

    // A null definition reaches back to the call argument on paths that have not assigned the parameter.
    private sealed record Write(LocalVariable Local, Expression? Value);

    private sealed class ReachingWrites(HashSet<LocalVariable> locals) : IFlowLattice<ImmutableHashSet<Write>>
    {
        public HashSet<LocalVariable> Locals { get; } = locals;

        public ImmutableHashSet<Write> Join(ImmutableHashSet<Write> left, ImmutableHashSet<Write> right)
        {
            return left.Union(right);
        }

        public bool Same(ImmutableHashSet<Write> left, ImmutableHashSet<Write> right)
        {
            return left.SetEquals(right);
        }

        public ImmutableHashSet<Write> Transfer(ImmutableHashSet<Write> state, FlowStep step)
        {
            var write = step switch
            {
                { Kind: FlowStepKind.Declare, Node: LocalDeclarationStatement { Initializer: { } value } local } => new Write(local.Local, value),
                { Kind: FlowStepKind.Evaluate, Node: AssignmentExpression { Target: LocalReferenceExpression target } assignment } => new Write(target.Local, assignment.Value),
                _ => null,
            };
            return write is not null && Locals.Contains(write.Local)
                ? state.Except(state.Where(prior => ReferenceEquals(prior.Local, write.Local))).Add(write)
                : state;
        }
    }
}