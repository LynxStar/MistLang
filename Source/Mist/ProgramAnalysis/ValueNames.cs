using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis;

/// <summary>
/// What one body calls the value it is asked about, and whose value each name is. A place is storage inside the value,
/// so storing to one changes the value, where storing to a local that merely refers to it does not. A local that is also
/// given something else names the value only where <see cref="ValueFlow"/> finds it may still hold it, unless the local's
/// own storage is what is asked about. What a call returns names the value only when the body that runs returns it, or
/// returns a reference to a place in it.
/// </summary>
internal sealed class ValueNames
{
    private readonly FlowGraphs flowGraphs;

    private readonly ValueBody body;
    private readonly ReturnedNames returned;
    private readonly Dictionary<object, object> owners = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<object> written = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<object> read = new(ReferenceEqualityComparer.Instance);
    private readonly Lookup solved;

    internal sealed record Lookup(object Function, Func<LocalReferenceExpression, bool> Holds, ValueFlow? Flow = null, Lookup? Caller = null);

    public ValueNames(FlowGraphs flowGraphs, ValueBody body, ReturnedNames? returned = null)
    {
        this.flowGraphs = flowGraphs;
        this.body = body;
        this.returned = returned ?? new ReturnedNames();
        Nodes = [.. BodyWalker.DescendantsAndSelf(body.Root)];

        foreach(var node in Nodes)
        {
            foreach(var write in SourceWrite.Leaves(node))
            {
                _ = written.Add(write.Target);
                if(write.OldRead is not null)
                {
                    _ = read.Add(write.Target);
                }
            }
        }

        if(body.Value is Parameter or LocalVariable)
        {
            owners.Add(KeyOf(body.Value), body.Value);
        }

        var initial = new Lookup(body.Root, static _ => true);
        bool named;
        do
        {
            named = false;
            foreach(var (local, owner) in Nodes.SelectMany(node => Given(node, initial)))
            {
                named |= owner is not null && owners.TryAdd(KeyOf(local), owner);
            }
        }
        while(named);

        if(owners.Count > 0 && Nodes.Any(node => Given(node, initial).Any(given => IsTracked(given.Local) && (given.Owner is null || node is not (LocalDeclarationStatement or IsPatternExpression)))))
        {
            var flow = new ValueFlow(flowGraphs, this, body);
            flow.Solve();
            solved = new Lookup(body.Root, flow.Holds, flow);
        }
        else
        {
            solved = initial;
        }
    }

    public IReadOnlyList<object> Nodes { get; }

    public static object KeyOf(object holder)
    {
        return (holder as LocalVariable)?.Parameter ?? holder;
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
        return ValueOf(expression, solved) is not null;
    }

    public bool IsPlace(Expression expression)
    {
        return PlaceOf(expression, solved) is not null;
    }

    private object? PlaceOf(Expression expression, Lookup lookup)
    {
        var named = Operands.Unwrapped(expression);
        if(ReferenceEquals(named, body.Value) || ReferenceEquals(expression, body.Value))
        {
            return named;
        }

        return SourcePlace.Of(named) switch
        {
            { Self: true } or { Backing: not null } => ValueOf(null, lookup),
            { Site: LocalReferenceExpression local } => IsPlace(local.Local) ? OwnerOf(local, lookup) : null,
            { Field.Modifiers.IsStatic: false, Receiver: var receiver } => ValueOf(receiver, lookup),
            { Property: { Setter.IsAuto: true, Modifiers.IsStatic: false }, Receiver: var receiver } => ValueOf(receiver, lookup),
            _ => ReturnedBy(named, lookup),
        };
    }

    public object? NamedBy(Expression expression, bool byReference)
    {
        return NamedBy(expression, byReference, solved);
    }

    private object? NamedBy(Expression expression, bool byReference, Lookup lookup)
    {
        return byReference ? PlaceOf(expression, lookup) : SharedOf(expression, lookup);
    }

    public object? ReturnedBy(Expression access)
    {
        return ReturnedBy(access, solved);
    }

    private object? ReturnedBy(Expression access, Lookup lookup, bool byReference = true)
    {
        var (member, modifiers, receiver) = access switch
        {
            _ when AccessorSlot.Of(access) is { Property: { } property } slot => ((object)property, property.Modifiers, slot.Receiver),
            _ when AccessorSlot.Of(access) is { Indexer: { } indexer } slot => (indexer, indexer.Modifiers, slot.Receiver),
            InvocationExpression { Method: { } method } call => (method, method.Modifiers, Operands.ReceiverOf(call)),
            _ => default,
        };

        var constrained = ReferenceEquals(body.Value, ValueBody.Constrained);
        if(modifiers.IsRef != byReference || (constrained && !byReference))
        {
            return null;
        }

        var entered = ValueBody.Entered(member);
        if(member is Method nested && !ValueBody.IsMember(nested))
        {
            if(Under(lookup, nested, access, byReference) is { } captured)
            {
                return captured;
            }
        }
        else if(entered is { } run && !modifiers.IsStatic && ValueOf(receiver, lookup) is { } owner && returned.OwnerIn(flowGraphs, run, byReference) is not null)
        {
            return owner;
        }

        return Handed(access, lookup).FirstOrDefault(lent => lent.Body is { } given && returned.OwnerIn(flowGraphs, given, byReference) is not null).Owner
            ?? (constrained && entered is { Root: var root } ? returned.OwnerIn(flowGraphs, new ValueBody(root, ValueBody.Constrained, false), byReference) : null);
    }

    public IEnumerable<(ValueBody? Body, object Owner, bool IsPlace)> Handed(object node)
    {
        return Handed(node, solved);
    }

    private IEnumerable<(ValueBody? Body, object Owner, bool IsPlace)> Handed(object node, Lookup lookup)
    {
        var (callee, arguments) = node switch
        {
            InvocationExpression { Signature: { } called } call => (called, call.Arguments),
            NewExpression { Constructor: { } constructor } creation => (constructor, creation.Arguments),
            _ when node is not CompoundAssignmentExpression && AppliedOperator.Of(node) is { } applied => (applied.Method, applied.Operands),
            _ => (null, []),
        };

        if(callee is null)
        {
            yield break;
        }

        if(callee.ClrReceiver is { Direction: ByRefDirection.Ref } && Operands.ReceiverOf((InvocationExpression)node) is { } lending)
        {
            foreach(var owner in Operands.Selected(lending).Select(value => PlaceOf(value, lookup)).OfType<object>())
            {
                yield return (null, owner, true);
            }
        }

        foreach(var input in ArgumentInput.Bind(arguments, callee.ParametersList))
        {
            if(input.Formal is null or { Modifier: { IsRef: true, IsReadonly: true } })
            {
                continue;
            }

            var isPlace = input.Modifier.IsRef;
            if(NamedBy(input.Source, isPlace, lookup) is { } owner)
            {
                yield return (ValueBody.Lent(callee, input.Ordinal, isPlace), owner, isPlace);
            }
        }
    }

    public IEnumerable<(LocalVariable Local, object? Owner)> Given(object node, Lookup lookup)
    {
        return node switch
        {
            LocalDeclarationStatement { Local: var local, Initializer: { } initial } => [(local, NamedBy(initial, local.IsRef, lookup))],
            RefRebindStatement when SourceBinding.Of(node) is { } binding => [(binding.Local, PlaceOf(binding.Source, lookup))],
            AssignmentExpression assignment => Stored(Deconstructions.Pairs(assignment), lookup),
            IsPatternExpression { Pattern.Binding: { } bound, Scrutinee: var tested } => [(bound, SharedOf(tested, lookup))],
            InvocationExpression { Parameters: not null } call => Filled(call),
            _ => Stored(SourceWrite.ExchangePairs(node), lookup),
        };
    }

    public bool IsTracked(LocalVariable local)
    {
        return owners.ContainsKey(KeyOf(local)) && !(body is { IsPlace: true, Value: LocalVariable { IsRef: false } } && ReferenceEquals(KeyOf(local), KeyOf(body.Value)));
    }

    public object? SharedOf(Expression expression, Lookup lookup)
    {
        return OwnedTypes.IsStructStorage(Operands.Unwrapped(expression).Type) ? null : ValueOf(expression, lookup);
    }

    private object? ValueOf(Expression? expression, Lookup lookup)
    {
        return expression is null ? body.Value is null ? body.Root : null
            : ConstrainedBy(expression.Type) ?? Operands.Selected(expression).Select(value => SelectedValue(value, lookup)).FirstOrDefault(owner => owner is not null);
    }

    private object? SelectedValue(Expression expression, Lookup lookup)
    {
        return ConstrainedBy(expression.Type) ?? expression switch
        {
            ThisExpression => ValueOf(null, lookup),
            LocalReferenceExpression local => !IsPlace(local.Local) || OwnedTypes.IsStructStorage(local.Local.Type) ? OwnerOf(local, lookup) : null,
            AsyncExpression started => ValueOf(started.Operand, lookup),
            AssignmentExpression stored => SharedOf(stored.Value, lookup) ?? (stored.IsCoalescing ? SharedOf(stored.Target, lookup) : null),
            _ when TaskResult.Dropped(expression) is { } task => ValueOf(task, lookup),
            _ when !OwnedTypes.IsValueHolder(expression.Type) => ReturnedBy(expression, lookup, byReference: false),
            _ when SourcePlace.Of(expression) is { Field: not null } or { Backing: not null } => PlaceOf(expression, lookup),
            _ => ReturnedBy(expression, lookup),
        };
    }

    private object? Under(Lookup caller, Method function, Expression access, bool byReference)
    {
        var declaration = function.SourceDeclaration ?? function;
        if(declaration.Body is not { } run)
        {
            return null;
        }

        for(var current = caller; current.Caller is not null; current = current.Caller)
        {
            if(ReferenceEquals(current.Function, declaration))
            {
                return null;
            }
        }

        // A step's state describes its own locals. Only restrictions from enclosing returns also apply inside the callee.
        bool held(LocalReferenceExpression reference)
        {
            return (caller.Caller is null || caller.Holds(reference)) && caller.Flow?.HoldsAt(access, reference) != false;
        }

        var inner = new Lookup(declaration, held, caller.Flow, caller);
        return BodyWalker.Returned(run, byReference).Select(value => NamedBy(value, byReference, inner)).FirstOrDefault(named => named is not null);
    }

    private object? ConstrainedBy(IMistType type)
    {
        return ReferenceEquals(body.Value, ValueBody.Constrained) ? ReadonlyConstrainedReceivers.Constrained(type) : null;
    }

    private bool IsPlace(LocalVariable local)
    {
        return body.Value is { } value && ReferenceEquals(KeyOf(local), KeyOf(value)) ? body.IsPlace : local.IsRef;
    }

    private object? OwnerOf(LocalReferenceExpression reference, Lookup lookup)
    {
        return owners.TryGetValue(KeyOf(reference.Local), out var owner) && lookup.Holds(reference) ? owner : null;
    }

    private IEnumerable<(LocalVariable, object?)> Stored(IEnumerable<(Expression Target, Expression Value)> stores, Lookup lookup)
    {
        return stores.Where(store => store.Target is LocalReferenceExpression { Local.IsRef: false })
            .Select(store => (((LocalReferenceExpression)store.Target).Local, SharedOf(store.Value, lookup)));
    }

    private static IEnumerable<(LocalVariable, object?)> Filled(InvocationExpression call)
    {
        return ArgumentInput.Outputs(call).OfType<LocalReferenceExpression>().Where(reference => !reference.Local.IsRef)
            .Select(reference => (reference.Local, (object?)null));
    }
}