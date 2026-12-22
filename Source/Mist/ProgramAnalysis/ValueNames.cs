using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis;

internal readonly record struct ValueBody(object Root, object? Value, bool IsPlace);

/// <summary>
/// What one body calls the value it is run on. The value is <c>this</c> when <see cref="ValueBody.Value"/> is null,
/// and otherwise the parameter or local that holds it. A place is storage inside the value, so storing to one changes
/// the value, where storing to a local that merely refers to it does not.
/// </summary>
internal sealed class ValueNames
{
    private readonly ValueBody body;
    private readonly HashSet<LocalVariable> holders = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<LocalVariable> places = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<object> written = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<object> read = new(ReferenceEqualityComparer.Instance);

    public ValueNames(ValueBody body)
    {
        this.body = body;
        Nodes = [.. BodyWalker.DescendantsAndSelf(body.Root)];

        foreach(var node in Nodes)
        {
            written.UnionWith(Stores(node));
            read.UnionWith(node is AssignmentExpression { IsCoalescing: false } ? [] : Stores(node));
        }

        bool named;
        do
        {
            named = false;
            foreach(var node in Nodes)
            {
                named |= Names(node);
            }
        }
        while(named);
    }

    public IReadOnlyList<object> Nodes { get; }

    public static IEnumerable<Expression> Stores(object node)
    {
        return node switch
        {
            AssignmentExpression assignment => Deconstructions.Pairs(assignment).Select(pair => pair.Target),
            CompoundAssignmentExpression compound => [compound.Target],
            _ => Exchanges.Written(node),
        };
    }

    public bool Reads(object access)
    {
        return !written.Contains(access) || read.Contains(access);
    }

    public bool Writes(object access)
    {
        return written.Contains(access);
    }

    public bool IsReceiver(Expression? expression)
    {
        return expression is null ? body.Value is null : Operands.Selected(expression).Any(IsValue);
    }

    public bool IsShared(Expression expression)
    {
        return !OwnedTypes.IsStructStorage(Operands.Unwrapped(expression).Type) && IsReceiver(expression);
    }

    public bool IsPlace(Expression expression)
    {
        return Operands.Unwrapped(expression) switch
        {
            ThisExpression or BackingFieldReferenceExpression or FieldReferenceExpression { Field.Modifiers.IsStatic: false } => body.Value is null,
            LocalReferenceExpression { Local: var local } => places.Contains(local) || (body.IsPlace && IsNamed(local)),
            MemberAccessExpression { Member: FieldResult { Field.Modifiers.IsStatic: false } or PropertyResult { Property.Modifiers: { IsRef: true, IsStatic: false } } } access
                => IsReceiver(access.Receiver),
            PropertyReferenceExpression { Property.Modifiers: { IsRef: true, IsStatic: false } } => body.Value is null,
            IndexExpression { Indexer.Modifiers.IsRef: true } index => IsReceiver(index.Receiver),
            InvocationExpression { Method.Modifiers: { IsRef: true, IsStatic: false } } call => IsReceiver(Operands.ReceiverOf(call)),
            MemberAccessExpression { Member: PropertyResult { Property: { Setter.IsAuto: true, Modifiers.IsStatic: false } } } access => IsReceiver(access.Receiver),
            PropertyReferenceExpression { Property: { Setter.IsAuto: true, Modifiers.IsStatic: false } } => body.Value is null,
            _ => false,
        };
    }

    private bool IsNamed(LocalVariable local)
    {
        return body.Value is { } value && (ReferenceEquals(local, value) || ReferenceEquals(local.Parameter, value));
    }

    private bool IsValue(Expression expression)
    {
        return expression switch
        {
            ThisExpression => body.Value is null,
            LocalReferenceExpression { Local: var local } => holders.Contains(local)
                || (places.Contains(local) || (IsNamed(local) && body.IsPlace) ? OwnedTypes.IsStructStorage(local.Type) : IsNamed(local)),
            FieldReferenceExpression or BackingFieldReferenceExpression or MemberAccessExpression { Member: FieldResult }
                => OwnedTypes.IsValueHolder(expression.Type) && IsPlace(expression),
            _ => false,
        };
    }

    private bool Names(object node)
    {
        return node switch
        {
            LocalDeclarationStatement { Local: { IsRef: true } reference, Initializer: { } source } => IsPlace(source) && places.Add(reference),
            RefRebindStatement { Local: { } reference, Source: var source } => IsPlace(source) && places.Add(reference),
            LocalDeclarationStatement { Local: var local, Initializer: { } initial } => IsShared(initial) && holders.Add(local),
            AssignmentExpression { Target: LocalReferenceExpression { Local: { IsRef: false } local }, Value: var value } => IsShared(value) && holders.Add(local),
            IsPatternExpression { Pattern.Binding: { } bound, Scrutinee: var tested } => IsShared(tested) && holders.Add(bound),
            _ => false,
        };
    }
}