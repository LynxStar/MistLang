using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Model = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// Which members take a plain struct receiver as a loan that finds its storage again on each use. A StrongBox cannot name a
/// field or an array element, and C# cannot keep the reference a loan returns across an await, so a member qualifies only
/// when a call lends it such a location and no expression in its body holds the receiver's storage while it suspends. A store
/// in the receiver and a call on it only take the awaited value first (<see cref="SettlesBeforeUse"/>), so neither holds it. A void
/// argument moves ahead of its call and can leave the receiver bound to a reference, which no loan can capture.
/// </summary>
internal static class AsyncReceiverLoans
{
    public static IReadOnlyDictionary<object, bool> Of(Model model)
    {
        var roots = new Dictionary<object, object>(ReferenceEqualityComparer.Instance);
        var owners = new Dictionary<object, MemberType?>(ReferenceEqualityComparer.Instance);
        var wanted = new HashSet<object>(ReferenceEqualityComparer.Instance);
        foreach(var source in EmittedSources.Bodies(model))
        {
            object? member = source.Member switch
            {
                Method method => AsyncPromotion.Declaration(method),
                Property property => AsyncAccessors.Owning(source.Root, property.Getter, property.Setter),
                Indexer indexer => AsyncAccessors.Owning(source.Root, indexer.Getter, indexer.Setter),
                _ => null,
            };
            if(member is not null)
            {
                _ = roots.TryAdd(member, source.Root);
                _ = owners.TryAdd(member, (source.Member as Method)?.DeclaringType);
            }

            wanted.UnionWith(Uses(source.Root, owner: null).Where(use => use.Receiver is { } receiver && NamesInnerStorage(receiver)).Select(use => use.Member));
        }

        wanted.UnionWith(SlotWriters.Lending());
        foreach(var stored in StoredDefaults.InScope ?? [])
        {
            roots.Add(stored.Member, stored.Member.Body!);
            owners.Add(stored.Member, stored.Receiver);
        }

        _ = wanted.RemoveWhere(member => !roots.ContainsKey(member));
        var pending = new Queue<object>(wanted);
        while(pending.TryDequeue(out var member))
        {
            foreach(var callee in PassedTo(member, roots[member], owners[member]).Where(callee => roots.ContainsKey(callee) && wanted.Add(callee)))
            {
                pending.Enqueue(callee);
            }
        }

        var asked = wanted.ToList();
        _ = wanted.RemoveWhere(member => HoldsReceiver(member, roots[member], owners[member]));
        while(wanted.RemoveWhere(member => PassedTo(member, roots[member], owners[member]).Any(callee => !wanted.Contains(callee))) > 0)
        {
        }

        return asked.ToDictionary(member => member, wanted.Contains, ReferenceEqualityComparer.Instance);
    }

    private static bool HoldsReceiver(object member, object body, MemberType? owner)
    {
        if(SlotWriters.CellDefaultsOf(member) is { Count: > 0 } cells)
        {
            return cells.Exists(cell =>
            {
                using var stating = cell.Restating();
                return HoldsReceiver(body, cell.Owner);
            });
        }

        using var restating = StoredDefaults.Of(member)?.Restating();
        return HoldsReceiver(body, owner, StoredDefaults.Synchronous(member as Method) is not null);
    }

    internal static bool HoldsReceiver(object body, MemberType? owner = null, bool blocks = false)
    {
        var nodes = BodyWalker.DescendantsAndSelf(body).ToList();
        if(blocks)
        {
            return nodes.Any(node => node switch
            {
                NewExpression creation => LendsCell(creation.Arguments, creation.Constructor?.ParametersList, creation.Constructor),
                InvocationExpression call => LendsCell(call.Arguments, call.Parameters, call.Method),
                _ => false,
            });
        }

        return nodes.Any(node => node switch
        {
            Expression expression when SettlesBeforeUse(expression, owner) => false,
            AssignmentExpression assignment => Suspends(assignment.Value)
                && Deconstructions.Pairs(assignment).Any(pair => OnReceiver(pair.Target)),
            CompoundAssignmentExpression compound => OnReceiver(compound.Target)
                && (Suspends(compound.Value) || AsyncOperators.Applies(AsyncOperators.Called(compound))),
            SwapExpression or ReplaceExpression => Suspends(node) && Exchanges.Written(node).Any(OnReceiver),
            IndexExpression index => IsValue(index.Receiver) && OnReceiver(index.Receiver) && Suspends(index.Index),
            NewExpression creation => LendsReceiver(creation.Arguments, creation.Constructor?.ParametersList, creation.Constructor),
            InvocationExpression call => LendsReceiver(call.Arguments, call.Parameters, call.Method) || (CallsOnReceiver(call, owner) && call.Arguments.Any(Suspends) && !LendsBeforeArguments(call)),
            _ => false,
        });
    }

    internal static bool SettlesBeforeUse(Expression expression, MemberType? owner = null)
    {
        return expression switch
        {
            AssignmentExpression assignment => SettlesStore(assignment.Target, assignment.Value),
            IndexExpression index => IsOwnMember(index) && Suspends(index.Index),
            CompoundAssignmentExpression compound => SettlesStore(compound.Target, compound.Value)
                && !AsyncOperators.Applies(AsyncOperators.Called(compound)) && !OwnedTypes.IsOwnedValue(compound.Target.Type, CloneDemand.Clones ?? FlowGraphs.Shared.Clones),
            SwapExpression or ReplaceExpression => Suspends(expression) && Exchanges.Written(expression).Where(OnReceiver) is var written && written.Any() && written.All(IsOwnMember),
            InvocationExpression call => CallsOnReceiver(call, owner) && call.Arguments.Any(Suspends) && UnitHoisting.LendsOnlyOutside(call, ReachesReceiver),
            _ => false,
        };
    }

    private static bool SettlesStore(Expression target, Expression value)
    {
        return IsOwnMember(target) && (Suspends(value) ? !BodyEmitter.ReturnsLocation(target) : target is IndexExpression index && Suspends(index.Index));
    }

    private static bool IsOwnMember(Expression target)
    {
        return OnReceiver(target) && target switch
        {
            ThisExpression or FieldReferenceExpression or BackingFieldReferenceExpression or MemberAccessExpression { IsConditional: false, Member: FieldResult } => true,
            PropertyReferenceExpression { Property: var property } => !IsPromoted(property.Getter, property.Setter),
            MemberAccessExpression { IsConditional: false, Member: PropertyResult { Property: var property } } => !IsPromoted(property.Getter, property.Setter),
            IndexExpression { Indexer: var indexer } => !IsPromoted(indexer?.Getter, indexer?.Setter),
            _ => false,
        };
    }

    private static bool IsPromoted(params PropertyAccessor?[] accessors)
    {
        return accessors.Any(accessor => accessor is not null && AsyncPromotion.IsPromoted(accessor));
    }

    private static bool LendsCell(IReadOnlyList<Expression> arguments, IReadOnlyList<Parameter>? signature, Method? callee)
    {
        return arguments.Where((argument, index) => Filled(arguments, index, signature, callee) is { } parameter
            && AsyncLentLocations.TakesCell(callee, parameter) && Operands.Selected(argument).Any(leaf => leaf is ThisExpression)).Any();
    }

    private static Parameter? Filled(IReadOnlyList<Expression> arguments, int index, IReadOnlyList<Parameter>? signature, Method? callee)
    {
        var parameters = callee is null ? signature : AsyncPromotion.Declaration(callee).ParametersList;
        return parameters is not null && ValuePack.SlotOf(parameters, arguments.Count, index) is var slot && slot < parameters.Count ? parameters[slot] : null;
    }

    private static bool LendsReceiver(IReadOnlyList<Expression> arguments, IReadOnlyList<Parameter>? signature, Method? callee)
    {
        for(var i = 0; i < arguments.Count; i++)
        {
            if(Filled(arguments, i, signature, callee) is not { } parameter || !LendingConvention.PassesLocation(parameter))
            {
                continue;
            }

            if(AsyncLentLocations.TakesCell(callee, parameter)
                ? Operands.Selected(arguments[i]).Any(leaf => leaf is ThisExpression)
                : OnReceiver(arguments[i]) && arguments.Where((_, index) => index != i).Any(Suspends))
            {
                return true;
            }
        }

        return false;
    }

    private static bool CallsOnReceiver(InvocationExpression call, MemberType? owner)
    {
        if(call.Method is not { Modifiers.IsStatic: false } method)
        {
            return false;
        }

        return Operands.ReceiverOf(call) is { } receiver
            ? IsValue(receiver) && OnReceiver(receiver) && !(receiver is ThisExpression && AsyncStructReceiver.AcceptsStorage(QualifiedCall.Callee(call)))
            : method.DeclaringType is StructType or AbstractType && !AsyncStructReceiver.AcceptsStorage(QualifiedCall.Callee(method, target: null, call.DefaultClosing, owner));
    }

    private static IReadOnlyList<object> PassedTo(object member, object body, MemberType? owner)
    {
        if(SlotWriters.CellDefaultsOf(member) is { Count: > 0 } cells)
        {
            return [.. cells.SelectMany(cell =>
            {
                using var stating = cell.Restating();
                return PassedTo(body, cell.Owner).SelectMany(StoredDefaults.Alternatives).ToList();
            }), .. BodyWalker.DescendantsAndSelf(body).Select(DefaultMemberDuplication.NamedOnThis).OfType<Method>().Where(called => SlotWriters.CellDefaultsOf(called).Count > 0)];
        }

        using var restating = StoredDefaults.Of(member)?.Restating();
        return [.. PassedTo(body, owner).SelectMany(StoredDefaults.Alternatives)];
    }

    private static IEnumerable<object> PassedTo(object body, MemberType? owner)
    {
        return Uses(body, owner).Where(use => use.Receiver is null or ThisExpression).Select(use => use.Member)
            .Concat(BodyWalker.DescendantsAndSelf(body).OfType<InvocationExpression>().Where(LendsBeforeArguments).Select(call => AsyncPromotion.Declaration(QualifiedCall.Callee(call)!)));
    }

    private static bool LendsBeforeArguments(InvocationExpression call)
    {
        return AsyncStructReceiver.AcceptsStorage(QualifiedCall.Callee(call)) && Operands.ReceiverOf(call) is { } receiver && NamesInnerStorage(receiver) && OnReceiver(receiver)
            && call.Arguments.Any(Suspends)
            && !call.Arguments.SelectMany(PurityJudge.ScopeNodes).OfType<InvocationExpression>().Any(argument => OptionalUnion.IsVoid(argument.Type));
    }

    private static IEnumerable<(object Member, Expression? Receiver)> Uses(object body, MemberType? owner)
    {
        foreach(var expression in BodyWalker.DescendantsAndSelf(body).OfType<Expression>())
        {
            if(expression is InvocationExpression { Receiver: not MemberAccessExpression { IsConditional: true } } call
                && QualifiedCall.Callee(call.Method, Operands.ReceiverOf(call), call.DefaultClosing, owner) is { } callee && AsyncStructReceiver.AcceptsStorage(callee))
            {
                yield return (AsyncPromotion.Declaration(callee), Operands.ReceiverOf(call));
            }
            else if(AsyncAccessors.IsUse(expression))
            {
                var target = expression is AssignmentExpression assignment ? assignment.Target : expression;
                if(AsyncAccessorReceiver.At(target, AsyncAccessors.Called(expression)) is { HasCell: true } accessor)
                {
                    yield return (accessor.Accessor, AsyncAccessorReceiver.ExplicitReceiver(target));
                }
            }
        }
    }

    internal static bool NamesInnerStorage(Expression receiver)
    {
        return !LendingConvention.Located(receiver.Type) && Operands.Unwrapped(receiver) is FieldReferenceExpression
            or MemberAccessExpression { IsConditional: false, Member: FieldResult } or IndexExpression { Indexer: null, Slice: null };
    }

    private static bool OnReceiver(Expression expression)
    {
        return Operands.Unwrapped(expression) switch
        {
            ThisExpression or FieldReferenceExpression { Field.Modifiers.IsStatic: false }
                or BackingFieldReferenceExpression { Property.Modifiers.IsStatic: false }
                or PropertyReferenceExpression { Property.Modifiers.IsStatic: false } => true,
            MemberAccessExpression { Receiver: var owner } => IsValue(owner) && OnReceiver(owner),
            IndexExpression { Receiver: var owner } => IsValue(owner) && OnReceiver(owner),
            _ => false,
        };
    }

    private static bool ReachesReceiver(Expression location)
    {
        return Operands.Selected(location).Any(leaf => OnReceiver(leaf) || BodyEmitter.ReturnsLocation(leaf));
    }

    private static bool IsValue(Expression expression)
    {
        return !TypeNameEmitter.IsHeldByReference(expression.Type);
    }

    private static bool Suspends(object body)
    {
        return PurityJudge.ScopeNodes(body).Any(node => BodyEmitter.EvaluatedAwait(node, awaitsConditionalTasks: true) is not null
            || (node is Pattern { Binding: { } binding } && TaskResult.Awaits(binding.Type)));
    }
}