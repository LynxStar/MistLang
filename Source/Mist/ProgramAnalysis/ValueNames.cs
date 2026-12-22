using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis;

/// <summary>
/// What one body calls the value it is asked about, and whose value each name is. A place is storage inside the value,
/// so storing to one changes the value, where storing to a local that merely refers to it does not. A local that is also
/// given something else names the value only where <see cref="ValueFlow"/> finds it may still hold it. A reference a
/// member returns is a place only when its body returns one, so lending a static or another object's field is not.
/// </summary>
internal sealed class ValueNames
{
    private readonly ValueBody body;
    private readonly ReturnedPlaces returned;
    private readonly Dictionary<object, object> owners = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<object> written = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<object> read = new(ReferenceEqualityComparer.Instance);
    private Func<LocalReferenceExpression, bool> holds = static _ => true;

    public ValueNames(ValueBody body, ReturnedPlaces? returned = null)
    {
        this.body = body;
        this.returned = returned ?? new ReturnedPlaces();
        Nodes = [.. BodyWalker.DescendantsAndSelf(body.Root)];

        foreach(var node in Nodes)
        {
            written.UnionWith(Stores(node));
            read.UnionWith(node is AssignmentExpression { IsCoalescing: false } ? [] : Stores(node));
        }

        if(body.Value is Parameter or LocalVariable)
        {
            owners.Add(KeyOf(body.Value), body.Value);
        }

        bool named;
        do
        {
            named = false;
            foreach(var (local, owner) in Nodes.SelectMany(Given))
            {
                named |= owner is not null && owners.TryAdd(KeyOf(local), owner);
            }
        }
        while(named);

        if(owners.Count > 0 && Nodes.Any(node => Given(node).Any(given => IsTracked(given.Local) && (given.Owner is null || node is not (LocalDeclarationStatement or IsPatternExpression)))))
        {
            holds = new ValueFlow(this, body).Holds;
        }
    }

    public IReadOnlyList<object> Nodes { get; }

    public static object KeyOf(object holder)
    {
        return (holder as LocalVariable)?.Parameter ?? holder;
    }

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
        return ValueOf(expression) is not null;
    }

    public bool IsPlace(Expression expression)
    {
        return PlaceOf(expression) is not null;
    }

    public object? PlaceOf(Expression expression)
    {
        return Operands.Unwrapped(expression) switch
        {
            var named when ReferenceEquals(named, body.Value) || ReferenceEquals(expression, body.Value) => named,
            ThisExpression or BackingFieldReferenceExpression or FieldReferenceExpression { Field.Modifiers.IsStatic: false } => ValueOf(null),
            LocalReferenceExpression local => IsPlace(local.Local) ? OwnerOf(local) : null,
            MemberAccessExpression { Member: FieldResult { Field.Modifiers.IsStatic: false } } access => ValueOf(access.Receiver),
            MemberAccessExpression { Member: PropertyResult { Property: { Setter.IsAuto: true, Modifiers.IsStatic: false } } } access => ValueOf(access.Receiver),
            PropertyReferenceExpression { Property: { Setter.IsAuto: true, Modifiers.IsStatic: false } } => ValueOf(null),
            var access => ReturnedBy(access),
        };
    }

    public object? ReturnedBy(Expression access)
    {
        var (member, modifiers, receiver) = access switch
        {
            MemberAccessExpression { Member: PropertyResult { Property: { } property } } read => ((object)property, property.Modifiers, read.Receiver),
            PropertyReferenceExpression { Property: var property } => (property, property.Modifiers, null),
            IndexExpression { Indexer: { } indexer } index => (indexer, indexer.Modifiers, index.Receiver),
            InvocationExpression { Method: { } method } call => (method, method.Modifiers, Operands.ReceiverOf(call)),
            _ => default,
        };

        if(!modifiers.IsRef)
        {
            return null;
        }

        var entered = ValueBody.Entered(member);
        if(entered is { } run && !modifiers.IsStatic && ValueOf(receiver) is { } owner && returned.OwnerIn(run) is not null)
        {
            return owner;
        }

        var handed = access is InvocationExpression { Method: { } callee } invocation ? Handed(callee, invocation.Arguments) : [];
        return handed.FirstOrDefault(lent => lent.Body is { } given && returned.OwnerIn(given) is not null).Owner
            ?? (ReferenceEquals(body.Value, ValueBody.Constrained) && entered is { Root: var root } ? returned.OwnerIn(new ValueBody(root, ValueBody.Constrained, false)) : null);
    }

    public IEnumerable<(ValueBody? Body, object Owner, bool IsPlace)> Handed(Method callee, IReadOnlyList<Expression> arguments)
    {
        for(var i = 0; i < arguments.Count; i++)
        {
            var slot = ValuePack.SlotOf(callee.ParametersList, arguments.Count, i);
            if(slot < 0 || slot >= callee.ParametersList.Count || callee.ParametersList[slot].Modifier is { IsRef: true, IsReadonly: true })
            {
                continue;
            }

            var isPlace = callee.ParametersList[slot].Modifier.IsRef;
            if((isPlace ? PlaceOf(arguments[i]) : SharedOf(arguments[i])) is { } owner)
            {
                yield return (ValueBody.Lent(callee, slot, isPlace), owner, isPlace);
            }
        }
    }

    public IEnumerable<(LocalVariable Local, object? Owner)> Given(object node)
    {
        return node switch
        {
            LocalDeclarationStatement { Local: var local, Initializer: { } initial } => [(local, local.IsRef ? PlaceOf(initial) : SharedOf(initial))],
            RefRebindStatement { Local: { } reference, Source: var source } => [(reference, PlaceOf(source))],
            AssignmentExpression assignment => Stored(Deconstructions.Pairs(assignment)),
            IsPatternExpression { Pattern.Binding: { } bound, Scrutinee: var tested } => [(bound, SharedOf(tested))],
            InvocationExpression { Parameters: { } parameters } call => Filled(call.Arguments, parameters),
            _ => Stored(Exchanges.Stores(node)),
        };
    }

    public bool IsTracked(LocalVariable local)
    {
        return owners.ContainsKey(KeyOf(local));
    }

    public T Under<T>(Func<LocalReferenceExpression, bool> held, Func<T> read)
    {
        var outer = holds;
        holds = held;
        try
        {
            return read();
        }
        finally
        {
            holds = outer;
        }
    }

    public object? SharedOf(Expression expression)
    {
        return OwnedTypes.IsStructStorage(Operands.Unwrapped(expression).Type) ? null : ValueOf(expression);
    }

    private object? ValueOf(Expression? expression)
    {
        return expression is null ? body.Value is null ? body.Root : null
            : ConstrainedBy(expression.Type) ?? Operands.Selected(expression).Select(SelectedValue).FirstOrDefault(owner => owner is not null);
    }

    private object? SelectedValue(Expression expression)
    {
        return ConstrainedBy(expression.Type) ?? expression switch
        {
            ThisExpression => ValueOf(null),
            LocalReferenceExpression local => !IsPlace(local.Local) || OwnedTypes.IsStructStorage(local.Local.Type) ? OwnerOf(local) : null,
            _ when !OwnedTypes.IsValueHolder(expression.Type) => null,
            FieldReferenceExpression or BackingFieldReferenceExpression or MemberAccessExpression { Member: FieldResult } => PlaceOf(expression),
            _ => ReturnedBy(expression),
        };
    }

    private object? ConstrainedBy(IMistType type)
    {
        return ReferenceEquals(body.Value, ValueBody.Constrained) ? ReadonlyConstrainedReceivers.Constrained(type) : null;
    }

    private bool IsPlace(LocalVariable local)
    {
        return body.Value is { } value && ReferenceEquals(KeyOf(local), KeyOf(value)) ? body.IsPlace : local.IsRef;
    }

    private object? OwnerOf(LocalReferenceExpression reference)
    {
        return owners.TryGetValue(KeyOf(reference.Local), out var owner) && holds(reference) ? owner : null;
    }

    private IEnumerable<(LocalVariable, object?)> Stored(IEnumerable<(Expression Target, Expression Value)> stores)
    {
        return stores.Where(store => store.Target is LocalReferenceExpression { Local.IsRef: false })
            .Select(store => (((LocalReferenceExpression)store.Target).Local, SharedOf(store.Value)));
    }

    private static IEnumerable<(LocalVariable, object?)> Filled(IReadOnlyList<Expression> arguments, IReadOnlyList<Parameter> parameters)
    {
        return arguments.Zip(parameters)
            .Where(pair => pair.Second.Modifier.Direction is ByRefDirection.Out && pair.First is LocalReferenceExpression { Local.IsRef: false })
            .Select(pair => (((LocalReferenceExpression)pair.First).Local, (object?)null));
    }
}