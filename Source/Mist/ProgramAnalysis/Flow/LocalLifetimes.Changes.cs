using System.Collections.Immutable;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Holdings = System.Collections.Immutable.ImmutableDictionary<object, Mist.ProgramAnalysis.Flow.Holding>;

namespace Mist.ProgramAnalysis.Flow;

internal sealed partial class LocalLifetimes
{
    private readonly record struct Change(object Owner, bool Owned, Expression At, bool AtArgument = false, ArgumentSelection? Deferred = null);

    private IEnumerable<Change> Changes(Holdings state, FlowStep step)
    {
        if(step is { Kind: FlowStepKind.Evaluate, Node: Expression expression } && owners.Owns(expression)
            && ResultTransfers.Source(expression) is { } input && Source(input, state) is { } previous)
        {
            yield return new(previous, false, expression);
        }

        if(step is { Kind: FlowStepKind.Evaluate, Node: Expression leaf } && selected.TryGetValue(leaf, out var selection) && Chosen(leaf, state) is { } chosen)
        {
            yield return new(chosen, false, leaf, Deferred: selection.Deferred);
        }

        foreach(var change in step.Kind == FlowStepKind.Evaluate ? AliasableChanges(step.Node, state) : [])
        {
            yield return change;
        }

        switch(step)
        {
            case { Kind: FlowStepKind.Evaluate, Node: Expression installed }
                when owners.InstalledFrom(installed) is { } holder && state.ContainsKey(holder):
                yield return new(holder, false, installed);
                break;

            case { Kind: FlowStepKind.Declare, Node: LocalDeclarationStatement { Initializer: { } initializer } declaration }
                when owners.Owns(declaration.Local) && Source(initializer, state) is { } source:
                yield return new(source, false, initializer);
                break;

            case { Kind: FlowStepKind.Introduce, Variable: { } introduced }
                when owners.ElementOf(introduced) is { } element:
                var siblings = step.Node is TupleDeconstructionStatement { Initializer: TupleLiteralExpression tuple } ? tuple.Elements : [element];
                foreach(var handed in HandedOn(siblings, siblings.TakeWhile(sibling => !ReferenceEquals(sibling, element)).Count(), state, tuple: true))
                {
                    yield return handed;
                }

                break;

            case { Kind: FlowStepKind.Evaluate, Node: AssignmentExpression assignment }:
                if(owners.TargetOf(assignment.Target) is { } target && state.ContainsKey(target))
                {
                    if(Source(assignment.Value, state) is { } moved && !ReferenceEquals(moved, target))
                    {
                        yield return new(moved, false, assignment.Value);
                    }

                    yield return new(target, true, assignment);
                }
                else if(Keeps(flowGraphs, assignment.Target, assignment.Value) && Source(assignment.Value, state) is { } stored)
                {
                    yield return new(stored, false, assignment.Value);
                }

                foreach(var held in IndexHandoffs.OperandsOf(assignment) is { Count: > 0 } indexed ? HeldOperands.At(flowGraphs, indexed, 0).Where(state.ContainsKey) : [])
                {
                    yield return new(held, false, assignment.Value);
                }

                break;

            case { Kind: FlowStepKind.Evaluate, Node: CompoundAssignmentExpression compound }
                when owners.TargetOf(compound.Target) is { } updated && state.ContainsKey(updated):
                yield return new(updated, true, compound);
                break;

            case { Kind: FlowStepKind.Evaluate, Node: ReturnStatement { Value: { } returned } } when Source(returned, state) is { } source:
                yield return new(source, false, returned);
                break;

            case { Kind: FlowStepKind.Evaluate, Node: InvocationExpression invocation }:
                foreach(var passed in Passed(invocation.Arguments, invocation.Parameters, state))
                {
                    yield return passed;
                }

                foreach(var held in OwnedReceivers.OperandsOf(flowGraphs, invocation) is var called && called.Count > invocation.Arguments.Count
                    ? HeldOperands.At(flowGraphs, called, 0).Where(state.ContainsKey) : [])
                {
                    yield return new(held, false, called[Settled(flowGraphs, called, 0)], AtArgument: true);
                }

                if(invocation is { Method.Name: "Drop", Receiver: MemberAccessExpression { Receiver: var receiver } }
                    && Source(receiver, state) is { } dropped)
                {
                    yield return new(dropped, false, receiver);
                }
                else if(OwnedReceivers.Takes(flowGraphs, invocation) && ReceiverOf(invocation, state) is { } taken)
                {
                    var operands = OwnedReceivers.OperandsOf(flowGraphs, invocation);
                    var handed = operands.Count - invocation.Arguments.Count - 1;
                    var settled = Settled(flowGraphs, operands, handed);
                    yield return settled > handed
                        ? new(taken, false, operands[settled], AtArgument: true)
                        : new(taken, false, Operands.ReceiverOf(invocation) ?? invocation.Receiver);
                }

                break;

            case { Kind: FlowStepKind.Evaluate, Node: ReplaceExpression replace } when BorrowedElements.SelectLease(replace.Slot.Type, replace.Value) is null && Source(replace.Value, state) is { } replaced:
                yield return new(replaced, false, replace.Value);
                break;

            case { Kind: FlowStepKind.Evaluate, Node: ArrayLiteralExpression literal }:
                for(var i = 0; i < literal.Elements.Count; i++)
                {
                    foreach(var stored in BorrowedElements.SelectLease(literal.ElementType, literal.Elements[i]) is null ? HandedOn(literal.Elements, i, state) : [])
                    {
                        yield return stored;
                    }
                }

                break;

            case { Kind: FlowStepKind.Evaluate, Node: NewExpression creation }:
                foreach(var passed in Passed(creation.Arguments, creation.Constructor?.ParametersList, state, InitializerExits.FollowArguments(creation)))
                {
                    yield return passed;
                }

                foreach(var entry in creation.Initializer.Where(entry => Stores(flowGraphs, entry)))
                {
                    foreach(var stored in HandedOn([entry.Value], 0, state, InitializerExits.Follow(creation, entry)))
                    {
                        yield return stored;
                    }
                }

                break;
        }
    }

    private IEnumerable<Change> AliasableChanges(object node, Holdings state)
    {
        foreach(var (operands, index) in node is IndexExpression access && plan.IsRepeated(access) ? [] : RelevantHandoffs.Of(flowGraphs, node))
        {
            if((owners.AliasableAt(operands[index]) ?? owners.LambdaParameterAt(operands[index])) is { } handed && state.ContainsKey(handed)
                && !(handed is Field or Property && RelevantHandoffs.PassesArgument(node, operands)))
            {
                var settled = Settled(flowGraphs, operands, index);
                yield return new(handed, false, operands[settled],
                    AtArgument: (settled != index && node is not AssignmentExpression) || (node is NewExpression creation && InitializerExits.FollowArguments(creation)));
            }
        }

        var written = node switch
        {
            AssignmentExpression { IsCoalescing: false } assignment => assignment.Target,
            CompoundAssignmentExpression compound => compound.Target,
            ReplaceExpression replace when owners.AliasableAt(replace.Slot) is LocalVariable => replace.Slot,
            ReplaceExpression { IsTake: false } replace when owners.AliasableAt(replace.Slot) is Field or Property => replace.Slot,
            _ => null,
        };
        if(written is not null && owners.AliasableAt(written) is { } renewed && state.TryGetValue(renewed, out var before)
            && !(before is Holding.Owned && owners.Tasks.ContainsKey(renewed)))
        {
            yield return new(renewed, true, (Expression)node);
        }
    }

    private static bool Keeps(FlowGraphs flowGraphs, Expression target, Expression value)
    {
        if(target is IndexExpression retained && BorrowedElements.In(retained.Receiver.Type))
        {
            return BorrowedElements.OtherAlternative(retained.Type, value) is { } stored && OwnedTypes.IsOwnedValue(stored, flowGraphs.Clones);
        }

        return OwnedSlots.OwnedSlot(target) is not null || target switch
        {
            IndexExpression { Indexer: null } index => OwnedTypes.OwnedArrayElement(index.Receiver.Type, flowGraphs.Clones) is not null,
            PropertyReferenceExpression { Property.IsProjectedStorage: true }
                or MemberAccessExpression { Member: PropertyResult { Property.IsProjectedStorage: true } } => IsTracked(flowGraphs, target.Type),
            FieldReferenceExpression { Field: var field } => Keeps(flowGraphs, field),
            MemberAccessExpression { Member: FieldResult { Field: var field } } => Keeps(flowGraphs, field),
            _ => false,
        };
    }

    internal static bool Stores(FlowGraphs flowGraphs, ObjectInitializerAssignment entry)
    {
        return entry.Member switch
        {
            FieldResult { Field: var field } => Keeps(flowGraphs, field) || (!field.Modifiers.IsStatic && IsRelevant(flowGraphs, field.Type)),
            PropertyResult { Property.Modifiers.IsStatic: false } => entry.TargetType is { } target && IsRelevant(flowGraphs, target),
            _ => false,
        };
    }

    private static bool Keeps(FlowGraphs flowGraphs, Field field)
    {
        return !field.Modifiers.IsStatic && (OwnedProvenance.IsOwned(field) || IsTracked(flowGraphs, field.Type));
    }

    private IEnumerable<Change> Passed(
        IReadOnlyList<Expression> arguments, IReadOnlyList<Parameter>? parameters, Holdings state, bool exitFollows = false)
    {
        for(var i = 0; i < arguments.Count; i++)
        {
            foreach(var passed in Hands(flowGraphs, arguments, parameters, i) ? HandedOn(arguments, i, state, exitFollows) : [])
            {
                yield return passed;
            }
        }
    }

    private IEnumerable<Change> HandedOn(IReadOnlyList<Expression> operands, int index, Holdings state, bool exitFollows = false, bool tuple = false)
    {
        var settled = Settled(flowGraphs, operands, index);
        var held = HeldOperands.At(flowGraphs, operands, index, exitFollows, tuple).Where(state.ContainsKey);
        return (Source(operands[index], state) is { } source ? held.Append(source) : held).Distinct(ReferenceEqualityComparer.Instance)
            .Select(owner => new Change(owner!, false, operands[settled], AtArgument: exitFollows || settled != index));
    }

    internal static bool Hands(FlowGraphs flowGraphs, IReadOnlyList<Expression> arguments, IReadOnlyList<Parameter>? parameters, int i)
    {
        return !Lends(parameters, i)
            && (!IsScoped(flowGraphs, arguments[i].Type) || (parameters is not null && i < parameters.Count && parameters[i].Modifier.Ownership == OwnershipKind.Owned));
    }

    private readonly record struct TakenValue(Expression Value, InvocationExpression? Call = null, Expression? SettlesAt = null);

    private IEnumerable<TakenValue> Taken(object node)
    {
        return node switch
        {
            LocalDeclarationStatement { Initializer: { } initializer } declaration when owners.Owns(declaration.Local) => [new(initializer)],
            ReturnStatement { Value: { } returned } => [new(returned)],
            ReplaceExpression { IsTake: false } replace when BorrowedElements.SelectLease(replace.Slot.Type, replace.Value) is null => [new(replace.Value)],
            AssignmentExpression assignment when owners.TargetOf(assignment.Target) is not null || Keeps(flowGraphs, assignment.Target, assignment.Value) => [new(assignment.Value)],
            ArrayLiteralExpression literal => literal.Elements.Where(value => BorrowedElements.SelectLease(literal.ElementType, value) is null).Select(value => new TakenValue(value)),
            TupleDeconstructionStatement deconstruction => deconstruction.Targets.Where(target => !IsRelevant(flowGraphs, target.Type))
                .Select(owners.ElementOf).OfType<Expression>().Select(element => new TakenValue(element)),
            InvocationExpression { Method.Name: "Drop", Receiver: MemberAccessExpression { Receiver: var dropped } } => [new(dropped)],
            InvocationExpression invocation => TakenReceiver(flowGraphs, invocation).Concat(TakenArguments(flowGraphs, invocation.Arguments, invocation.Parameters, invocation)),
            NewExpression creation => TakenArguments(flowGraphs, creation.Arguments, creation.Constructor?.ParametersList, null, InitializerExits.FollowArguments(creation))
                .Concat(creation.Initializer.Where(entry => Stores(flowGraphs, entry))
                    .Select(entry => new TakenValue(entry.Value, SettlesAt: InitializerExits.Follow(creation, entry) ? entry.Value : null))),
            _ => [],
        };
    }

    private static IEnumerable<TakenValue> TakenReceiver(FlowGraphs flowGraphs, InvocationExpression call)
    {
        if(OwnedReceivers.OperandsOf(flowGraphs, call) is var operands && operands.Count > call.Arguments.Count)
        {
            var settled = Settled(flowGraphs, operands, 0);
            yield return new TakenValue(operands[0], SettlesAt: settled == 0 ? null : operands[settled]);
        }
    }

    private static IEnumerable<TakenValue> TakenArguments(FlowGraphs flowGraphs,
        IReadOnlyList<Expression> arguments, IReadOnlyList<Parameter>? parameters, InvocationExpression? call, bool exitFollows = false)
    {
        for(var i = 0; i < arguments.Count; i++)
        {
            if(Peeled(flowGraphs, arguments[i]) is SwitchExpression or CoalesceExpression && Hands(flowGraphs, arguments, parameters, i))
            {
                var settled = Settled(flowGraphs, arguments, i);
                yield return new TakenValue(arguments[i], call, settled == i && !exitFollows ? null : arguments[settled]);
            }
        }
    }

    internal static Expression Peeled(FlowGraphs flowGraphs, Expression taken)
    {
        return Operands.Unwrapped(CloneCalls.Taken(flowGraphs, taken)) switch
        {
            ResultConstructionExpression construction => Peeled(flowGraphs, construction.Payload),
            ResultIdentityExpression identity => Peeled(flowGraphs, identity.Operand),
            var bare => bare,
        };
    }

    internal static int Settled(FlowGraphs flowGraphs, IReadOnlyList<Expression> arguments, int handed)
    {
        for(var last = arguments.Count - 1; last > handed; last--)
        {
            if(ArgumentMayThrow(flowGraphs, arguments[last]))
            {
                return last;
            }
        }

        return handed;
    }

    internal static bool ArgumentMayThrow(FlowGraphs flowGraphs, Expression argument)
    {
        return argument switch
        {
            TupleLiteralExpression tuple => tuple.Elements.Any(argument => ArgumentMayThrow(flowGraphs, argument)),
            SpreadExpression spread => ArgumentMayThrow(flowGraphs, spread.Operand),
            _ => MayThrow(flowGraphs, argument),
        };
    }

    private static bool ByReference(IReadOnlyList<Parameter>? parameters, int index)
    {
        return parameters is not null && index < parameters.Count && parameters[index].Modifier.IsRef;
    }

    private static bool Lends(IReadOnlyList<Parameter>? parameters, int index)
    {
        return ByReference(parameters, index)
            || (parameters is not null && index < parameters.Count && parameters[index].Modifier.Ownership is OwnershipKind.Frozen or OwnershipKind.Borrowed);
    }

    private bool NamesOneOwner(Expression selection)
    {
        return owners.OwnerOf(selection) is { } owner && !Operands.Selected(selection).Any(owners.HeldOperands.Contains)
            && !owners.HasHomeIn(owner, BodyWalker.DescendantsAndSelf(selection).ToHashSet(ReferenceEqualityComparer.Instance));
    }

    private bool IsHeldThrough(Expression leaf)
    {
        return leaf is not LocalReferenceExpression && owners.OwnerOf(leaf) is Expression held && owners.HeldOperands.Contains(held);
    }

    private object? Chosen(Expression leaf, Holdings state)
    {
        return leaf is LocalReferenceExpression { Local: var local } && state.ContainsKey(local) ? local
            : owners.LambdaParameterAt(leaf) is { } viewed && state.ContainsKey(viewed) ? viewed : Source(leaf, state);
    }

    private object? ReceiverOf(InvocationExpression call, Holdings state)
    {
        return Operands.ReceiverOf(call) is { } receiver ? Source(receiver, state)
            : owners.Receiver is { } own && state.ContainsKey(own) ? own : null;
    }

    private object? Source(Expression expression, Holdings state)
    {
        return owners.OwnerOf(expression) is { } owner && state.ContainsKey(owner) && !LifetimeOwners.RelevantOwner(flowGraphs, owner) ? owner : null;
    }

    private bool MayThrow(FlowStep step)
    {
        return step.Kind == FlowStepKind.Evaluate && !callees.Contains(step.Node) && step.Node switch
        {
            AssignmentExpression { Target: LocalReferenceExpression } => false,
            Expression expression when owners.AliasableAt(expression) is Property => false,
            Expression expression => MayThrow(flowGraphs, expression),
            ReturnStatement or BreakStatement or LocalFunctionStatement or ObjectInitializerAssignment => false,
            _ => true,
        };
    }

    internal static bool MayThrow(FlowGraphs flowGraphs, Expression expression)
    {
        return expression switch
        {
            CloneExpression copy when CloneCalls.Taken(flowGraphs, copy) is var moved && !ReferenceEquals(moved, copy) => MayThrow(flowGraphs, moved),
            // Binding a delegate can fail even when reading its receiver cannot.
            FunctionReferenceExpression reference => reference.Receiver is not (null or ThisExpression or TypeReferenceExpression)
                || reference.Captures.Count > 0,
            DefaultExpression defaulted => defaulted.Captures.Count > 0
                || (defaulted.Type is not ConcreteType { IsIntrinsic: true } && !OptionalUnion.IsOptional(defaulted.Type)),
            _ => expression is not (LiteralExpression or LocalReferenceExpression or ThisExpression
                or LambdaExpression or MethodGroupExpression or MethodReferenceExpression
                or TypeReferenceExpression or TypeLiteralExpression or NamespaceReferenceExpression or VoidLiteralExpression or TupleLiteralExpression
                or FieldReferenceExpression { Field.Modifiers.IsStatic: false }
                or MemberAccessExpression { Receiver: ThisExpression, Member: FieldResult { Field.Modifiers.IsStatic: false } }),
        };
    }
}