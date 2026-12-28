using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Facts;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Refinements;

/// <summary>
/// Which occurrences in one body leave an object reachable only through that body's own locals. The positions are a
/// whitelist, so a construct nobody considered hands the object to a possible external writer rather than keeping facts
/// about it. A local that is captured or lent by reference holds no such object, because it can change unseen, unless
/// only <see cref="ReadingFunctions"/> capture it.
/// </summary>
internal sealed class ObjectReach
{
    public static readonly ObjectReach None = new();

    private readonly HashSet<object> kept = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<object> leaving = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<LocalVariable> locals = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<object> callees = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<object> lent = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<object> iterated = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<object, IReadOnlyList<LocalVariable>> lending = new(ReferenceEqualityComparer.Instance);

    private ObjectReach()
    {
    }

    private ObjectReach(IReadOnlyList<object> nodes, FlowGraphs graphs)
    {
        var escapes = graphs.ReceiverEscapes;
        foreach(var node in nodes)
        {
            lent.UnionWith(Lent(node, graphs.Compounds));
            if(node is ForEachStatement loop && new IterationCalls(loop).Open is { Modifiers.IsReadonly: false })
            {
                _ = iterated.Add(loop.Collection);
            }

            if(node is InvocationExpression { Method: { DeclaringBlock: null } method, Receiver: MemberAccessExpression callee } && ObjectMembers.KeepsPrivate(escapes, method))
            {
                _ = callees.Add(callee);
            }
        }

        locals.UnionWith(nodes.OfType<LocalDeclarationStatement>().Select(declaration => declaration.Local)
            .Where(local => local is { IsRef: false, Parameter: null } and not SlotCapture));
        locals.ExceptWith(lent.OfType<LocalReferenceExpression>().Select(reference => reference.Local));

        var reading = ReadingFunctions.Of(nodes);
        locals.ExceptWith(nodes.Where(node => node is not LocalFunctionStatement function || !reading.Contains(function)).SelectMany(Captures.Outer));

        List<LocalVariable> exposed;
        do
        {
            Settle(nodes, escapes);
            exposed = [.. reading.SelectMany(function => ReadingFunctions.Exposed(function, Keeps, graphs.Compounds)).Where(locals.Contains)];
            locals.ExceptWith(exposed);
        }
        while(exposed.Count > 0);

        foreach(var function in reading)
        {
            lending[function] = [.. Captures.Outer(function).Where(locals.Contains)];
        }
    }

    private void Settle(IReadOnlyList<object> nodes, ThisEscapes escapes)
    {
        kept.Clear();
        leaving.Clear();
        foreach(var node in nodes)
        {
            var keeps = Keeps(node, escapes).ToHashSet<object>(ReferenceEqualityComparer.Instance);
            kept.UnionWith(keeps);
            leaving.UnionWith(BodyWalker.ChildrenOf(node).Where(child => !keeps.Contains(child)));
        }
    }

    public static ObjectReach Of(object root, FlowGraphs graphs)
    {
        return new ObjectReach(BodyWalker.DescendantsAndSelf(root).ToList(), graphs);
    }

    public bool Holds(LocalVariable local)
    {
        return locals.Contains(local);
    }

    public IReadOnlyList<LocalVariable> LentTo(object closure)
    {
        return lending.GetValueOrDefault(closure) ?? [];
    }

    public bool Keeps(Expression occurrence)
    {
        return kept.Contains(occurrence) && !leaving.Contains(occurrence);
    }

    public bool MayWriteByIterating(Expression occurrence)
    {
        return iterated.Contains(occurrence);
    }

    public static IEnumerable<Expression> Written(object node, FieldEffects effects)
    {
        var targets = node switch
        {
            AssignmentExpression assignment => [assignment.Target],
            CompoundAssignmentExpression compound => [compound.Target],
            _ => Exchanges.Written(node),
        };

        foreach(var receiver in targets.Select(ReceiverOf).OfType<Expression>())
        {
            yield return receiver;
        }

        if(node is InvocationExpression { Receiver: MemberAccessExpression callee } call && effects.MayWrite(call))
        {
            yield return callee.Receiver;
        }
        else if(node is MemberAccessExpression or IndexExpression && effects.MayWrite(node))
        {
            yield return ReceiverOf((Expression)node)!;
        }
    }

    private static Expression? ReceiverOf(Expression place)
    {
        return place switch
        {
            MemberAccessExpression access => access.Receiver,
            IndexExpression index => index.Receiver,
            _ => null,
        };
    }

    private IEnumerable<Expression> Keeps(object node, ThisEscapes escapes)
    {
        switch(node)
        {
            case ExpressionStatement statement:
                yield return statement.Expression;
                break;

            case LocalDeclarationStatement { Initializer: { } initializer } declaration when Holds(declaration.Local):
                yield return initializer;
                break;

            case AssignmentExpression { IsCoalescing: false, Target: LocalReferenceExpression target } assignment when Holds(target.Local):
                yield return assignment.Target;
                yield return assignment.Value;
                break;

            case ForEachStatement loop when new IterationCalls(loop).Open is { DeclaringBlock: null } begins && ObjectMembers.KeepsPrivate(escapes, begins):
                yield return loop.Collection;
                break;

            case BinaryExpression { OperatorKind: BinaryOperatorKind.Equal or BinaryOperatorKind.NotEqual, Operator: null or { Modifiers.IsIntrinsic: true } } compared:
                yield return compared.Left;
                yield return compared.Right;
                break;

            case MemberAccessExpression { IsConditional: false } access when KeepsReceiver(access, escapes):
                yield return access.Receiver;
                break;

            case IndexExpression { Indexer: { } indexer, Slice: null } index when !lent.Contains(index)
                && ObjectMembers.KeepsPrivate(escapes, indexer.Getter, indexer.Setter, indexer.Modifiers, indexer.Type, indexer.DeclaringType)
                && (new IndexCalls(index).FromEnd is not { } count || ObjectMembers.KeepsPrivate(escapes, count.Getter, count.Setter, count.Modifiers, count.Type, count.DeclaringType)):
                yield return index.Receiver;
                break;
        }
    }

    private bool KeepsReceiver(MemberAccessExpression access, ThisEscapes escapes)
    {
        return callees.Contains(access) || (!lent.Contains(access) && access.Member switch
        {
            TypeResult => true,
            FieldResult { Field: var field } => !field.Modifiers.IsRef && (IntegralTypes.Range(field.Type) is not null
                || !(OwnedTypes.IsStructStorage(field.Type) || Requirement.Unrefined(field.Type) is ProgramModel.Model.Types.TypeParameter)),
            PropertyResult { Property: var property } => ObjectMembers.KeepsPrivate(escapes, property.Getter, property.Setter, property.Modifiers, property.Type, property.DeclaringType),
            _ => false,
        });
    }

    private static IEnumerable<Expression> Lent(object node, CompoundAssignments compounds)
    {
        var places = node switch
        {
            AssignmentExpression assignment => Deconstructions.Pairs(assignment).Count() > 1 ? Deconstructions.Pairs(assignment).Select(pair => pair.Target) : [],
            CompoundAssignmentExpression => [],
            SwapExpression or ReplaceExpression => Exchanges.Written(node).OfType<LocalReferenceExpression>(),
            RefRebindStatement rebind => [rebind.Source],
            ReturnStatement { IsRef: true, Value: { } value } => [value],
            _ => UnseenWrites.Stores(node, compounds).Select(store => store.Target),
        };

        return places.Concat(Rules.FactFlow.WrittenArguments(node));
    }
}