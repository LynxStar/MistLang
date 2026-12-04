using System.Collections.Immutable;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Ownership;

/// <summary>
/// The rows that store a value and the rows that build one from parts. A store is written once, in
/// <see cref="Storing"/>, so an assignment and the store a compound assignment ends with cannot disagree on what a
/// target is: a setter call, a Write of a copyable field, or a Replace of an Owning_Slot. A store's value and its
/// target are the uses of one operation and are judged together (ownership-v3 Requirement 21.7). An exchange makes
/// <see cref="UseAction.Exchange"/> where an assignment makes a Replace, because it takes from a location that must
/// be Live, and it judges no shape: that the locations are distinct is the exchange shape rule's (Requirement 8.3).
/// </summary>
internal static partial class UsesTable
{
    private static Row[] Stores()
    {
        return
        [
            Row.For<AssignmentExpression>(AssignmentOperand, Assigning),
            Row.For<CompoundAssignmentExpression>(AssignmentOperand, Compounding),
            Row.For<SwapExpression>((_, _) => Stands.Nothing, (node, _, view) => Swapping(node, view)),
            Row.For<ReplaceExpression>(Yielded, (node, _, view) => Replacing(node, view)),
            Row.For<ResultIdentityExpression>((node, view) => Operand(node.Operand, view), (_, _, _) => []),
            Row.For<SpreadExpression>((node, view) => Operand(node.Operand, view), (_, _, _) => []),
            Row.For<ResultPropagationExpression>(
                (node, view) => view.IsOwnedValue(node.Type) ? Operand(node.Operand, view) with { First = [] } : Stands.Copy,
                (node, _, view) => Testing(view, node.Operand)),
            Row.For<ResultConstructionExpression>((_, _) => Stands.Copy, (node, _, view) => Gathering([node.Payload], _ => null, UseAction.Move, [], view)),
            Row.For<CoalesceExpression>(
                (node, view) => Either([Operand(node.Left, view) with { First = [] }, Operand(node.Right, view)]),
                (node, _, view) => Testing(view, node.Left)),
            Row.For<SwitchExpression>((node, view) => Either(node.Arms.Select(arm => Chosen(arm, view))), (_, _, _) => []),
            Row.For<SwitchArm>(Surviving, (node, step, view) => step.Kind == FlowStepKind.Run ? Arming(node, view) : []),
            Row.For<TupleLiteralExpression>(TupleResult, GatheringTuple),
            Row.For<ArrayLiteralExpression>((_, _) => Stands.Copy, (node, _, view) => Gathering(node.Elements, _ => (RowReason.Shared, node.Type), UseAction.Move, [], view)),
            Row.For<AnonymousObjectExpression>((_, _) => Stands.Copy, (node, _, view) => Gathering(node.Values, _ => (RowReason.Shared, node.Type), UseAction.Move, [], view)),
            Row.For<DefaultExpression>(Yielded, (node, _, view) => Gathering([], _ => null, UseAction.Move, YieldedBy(node, view), view)),
            Row.For<InterpolatedStringExpression>(
                (_, _) => Stands.Copy,
                (node, _, view) => [.. node.Parts.OfType<InterpolatedStringHole>().SelectMany(hole => Of(new FlowStep(FlowStepKind.Evaluate, hole), view))]),
            Row.For<InterpolatedStringHole>(
                (_, _) => Stands.Copy,
                (node, _, view) => Gathering([node.Expression], _ => (RowReason.ClrMemberOnOwnedValue, null), UseAction.Read, [], view)),
            Row.Inert<InterpolatedStringText>(Stands.Copy),
        ];
    }

    private static ImmutableArray<Place> YieldedBy(Expression node, BodyView view)
    {
        return view.IsOwnedValue(node.Type) ? [new Place(node)] : [];
    }

    private static ImmutableArray<Call> Running(IEnumerable<Stands> operands, Call call)
    {
        return call.Uses.IsEmpty && call.Starts.IsEmpty && call.Refused.IsEmpty ? Takes.After(operands) : Takes.After(operands, call);
    }

    private static bool Shares(Stands value, Expression from, IMistType? destination, BodyView view)
    {
        return HandsOwned(value, from, view) && destination is not (null or ErrorType) && !OwnedTypes.IsOwnedType(destination, view.Clones);
    }

    private static IMistType? SharedElement(TupleLiteralExpression node, int index, BodyView view)
    {
        return Inner(node.Type) is ITupleType tuple && index < tuple.ElementTypes.Count
            && Shares(Operand(node.Elements[index], view), node.Elements[index], tuple.ElementTypes[index], view) ? tuple.ElementTypes[index] : null;
    }

    private static ImmutableArray<Call> Gathering(IReadOnlyList<Expression> values, Func<int, (RowReason Reason, object? Subject)?> refuses, UseAction action, ImmutableArray<Place> starts, BodyView view)
    {
        var taken = new List<Stands>();
        var uses = new List<Use>();
        var refused = new List<RowRefusal>();

        for(var index = 0; index < values.Count; index++)
        {
            var value = Operand(values[index], view);

            if(HandsOwned(value, values[index], view) && refuses(index) is { } reason)
            {
                refused.Add(new RowRefusal(reason.Reason, values[index], reason.Subject));
                continue;
            }

            taken.Add(value);
            uses.AddRange(Takes.By(value, action, values[index], view));
        }

        return Running(taken, new Call { Uses = [.. uses], Starts = starts, Refused = [.. refused] });
    }

    private static Stands Computed(CompoundAssignmentExpression node, BodyView view)
    {
        return view.IsOwnedValue(node.ResultType) ? Stands.Temporary(node) : Stands.Copy;
    }

    private static ImmutableArray<Call> Assigning(AssignmentExpression node, FlowStep step, BodyView view)
    {
        if(step.Kind == FlowStepKind.Run)
        {
            return Made(Takes.By(Operand(node.Target, view), UseAction.Read, node.Target, view));
        }

        var stores = node.IsCoalescing
            ? Storing(node.Target, Operand(node.Value, view), node.Value, node, again: true, view)
            : StoreParts(node.Target, node.Value, node, view);

        return [.. stores, .. RefuseAssignmentValue(node, view)];
    }

    private static ImmutableArray<Call> Compounding(CompoundAssignmentExpression node, FlowStep step, BodyView view)
    {
        if(step.Kind != FlowStepKind.Evaluate)
        {
            return step.Kind == FlowStepKind.Run ? Of(new FlowStep(FlowStepKind.Evaluate, node.Target), view) : [];
        }

        var computed = Computed(node, view);
        var operated = node.Operator is { } called
            ? CallOf(called, view.Signatures.Of(called), null, Arguments([node.Target, node.Value], called.ParametersList, []), node, view, new CallResult(node, node.ResultType))
            : Takes.After([Operand(node.Value, view)]);
        var spent = computed.As == StandsAs.Temporary ? Dropped(computed, node.ResultType, node, view) : [];

        return [.. operated, .. Storing(node.Target, computed, node, node, again: true, view), .. spent, .. RefuseAssignmentValue(node, view)];
    }

    private static Stands AssignmentOperand(Expression node, BodyView view)
    {
        return HoldsOwnedOrDisciplined(node.Type, view) ? Stands.Nothing : Stands.Copy;
    }

    private static ImmutableArray<Call> RefuseAssignmentValue(Expression node, BodyView view)
    {
        return ResultIsUsed(node, view) && HoldsOwnedOrDisciplined(node.Type, view)
            ? [RefusedAt(RowReason.AssignmentValueUsed, node, null)]
            : [];
    }

    private static bool HoldsOwnedOrDisciplined(IMistType type, BodyView view)
    {
        var path = new List<(IMistType Container, string? Slot)>();
        return holds(type);

        bool holds(IMistType candidate)
        {
            return OwnedTypes.Unwrapped(candidate) switch
            {
                ITupleType tuple => tuple.ElementTypes.Any(holds),
                UnionType union => union.Constituents.Any(holds),
                AnonymousType anonymous => anonymous.Fields.Any(field => holds(field.Type)),
                var unwrapped => view.IsOwnedValue(candidate) || OwnedTypes.DisciplineOf(candidate) != SubstructuralDiscipline.None
                    || (AssignmentSequenceElement(unwrapped) is { } element
                        ? holds(element)
                        : ResultTransfers.Payloads(unwrapped).Any(holds) || holdsStorage(unwrapped)),
            };
        }

        bool holdsStorage(IMistType container)
        {
            var receiver = container as ConstructedType;
            if(OwnedTypes.IsValue(container))
            {
                var layout = ValueStorage.Describe(container);
                return layout.Fields.Any(field => holdsSlot(container, field.Name, field.Type))
                    || (layout.BaseType is { } parent && holdsSlot(container, null, parent))
                    || (!layout.IsComplete && holdsOpaqueArguments(receiver));
            }

            if(holdsOpaqueArguments(receiver))
            {
                return true;
            }

            if((receiver?.Definition ?? container) is not ClassType definition)
            {
                return false;
            }

            var closing = TypeSubstitution.ForReceiver(receiver);
            return InstanceStorage.Of(definition).Any(slot => holdsSlot(container, slot.Name, closing.Apply(slot.Type, interner: null)))
                || (definition.BaseType is { } inherited && holdsSlot(container, null, closing.Apply(inherited, interner: null)));
        }

        bool holdsOpaqueArguments(ConstructedType? receiver)
        {
            // Ambient metadata can omit private storage, so a closed argument may be stored even when no slot is visible.
            return receiver is { Definition: DeclaredType { ClrMetadataName: not null } }
                && (receiver.TypeArguments.Any(holds) || holdsOpaqueArguments(receiver.Enclosing));
        }

        bool holdsSlot(IMistType container, string? slot, IMistType stored)
        {
            if(path.Exists(entry => entry.Slot == slot && RepeatsAssignmentStorage(entry.Container, container)))
            {
                return false;
            }

            path.Add((container, slot));
            var restricted = holds(stored);
            path.RemoveAt(path.Count - 1);
            return restricted;
        }
    }

    private static IMistType? AssignmentSequenceElement(IMistType type)
    {
        return type is ConstructedType
        {
            Definition.FullyQualifiedName: "Standard.List<>" or "System.Collections.Generic.List<>",
            TypeArguments: [var element],
        } ? element : Indexability.ArrayElement(type);
    }

    private static bool RepeatsAssignmentStorage(IMistType earlier, IMistType later)
    {
        // A recursive field can construct ever larger type arguments, so equality alone does not end the search.
        return ContextKeys.Same(earlier, later)
            || (earlier is ConstructedType first && later is ConstructedType second && ReferenceEquals(first.Definition, second.Definition)
                && first.TypeArguments.Count == second.TypeArguments.Count
                && first.TypeArguments.Zip(second.TypeArguments).All(pair => ClosedContainment.RepeatsArgument(pair.First, pair.Second))
                && (first.Enclosing, second.Enclosing) switch
                {
                    (null, null) => true,
                    ({ } left, { } right) => RepeatsAssignmentStorage(left, right),
                    _ => false,
                });
    }

    private static ImmutableArray<Call> Storing(Expression target, Stands value, Expression from, object at, bool again, BodyView view)
    {
        if(LenderOf(target, view) is { } lender)
        {
            return [RefusedAt(RowReason.PendingTaskEscapes, target, lender)];
        }

        if(Setting(target, value, from, at, again, view) is { } set)
        {
            return set;
        }

        var slot = Operand(target, view);
        Place? written = target switch
        {
            LocalReferenceExpression { Local: var local } => new Place(local),
            ThisExpression => BodyView.ThisPlace,
            _ => null,
        };

        if(slot.As == StandsAs.Places && written is { } name && IsLeaseName(name, view))
        {
            return [RefusedAt(RowReason.LeaseNameAssigned, target, null)];
        }

        if(Shares(value, from, target.Type, view))
        {
            return [RefusedAt(RowReason.Shared, from, Destination(target))];
        }

        var stores = slot.As == StandsAs.Copy
            ? Takes.Location(slot, UseAction.Write, target, view)
            : [.. Takes.Location(slot, UseAction.Replace, target, view), .. slot.Places.IsEmpty ? [] : DropReads(target.Type, at, view, slot.Places)];

        var moves = Takes.By(value, UseAction.Move, from, view);
        var stored = at is AssignmentExpression { Target: TupleLiteralExpression group } && !ReferenceEquals(group, target) ? For(moves, target) : moves;

        return Running([slot, value], new Call { Uses = [.. stored, .. stores] });
    }

    private static object? Destination(Expression target)
    {
        return Operands.Unwrapped(target) switch
        {
            LocalReferenceExpression { Local: var local } => local,
            FieldReferenceExpression { Field: var field } => field,
            MemberAccessExpression { Member: FieldResult { Field: var field } } => field,
            _ => target.Type,
        };
    }

    private static ImmutableArray<Call>? Setting(Expression target, Stands value, Expression from, object at, bool again, BodyView view)
    {
        (object? Member, CallReceiver? Receiver) set = target switch
        {
            MemberAccessExpression { Member: PropertyResult found } access => (found.Property, ReceiverOf(access.Receiver, view)),
            PropertyReferenceExpression { Property: var named } => (named, ThisOf(named.Modifiers.IsStatic, named.DeclaringType, target, view)),
            ExtensionPropertyAccessExpression extension => (extension.Property, ReceiverOf(extension.Receiver, view)),
            IndexExpression indexed => (ForeignMembers.IndexerOf(indexed), ReceiverOf(indexed.Receiver, view)),
            _ => (null, null),
        };

        if(set.Member is not { } member)
        {
            return null;
        }

        var index = target as IndexExpression;
        var count = again ? null : index?.FromEnd?.Count;
        List<CallArgument> arguments =
        [
            .. index is not null && member is Indexer { ParametersList: [var position, ..] } ? [new CallArgument(index.Index, position)] : Array.Empty<CallArgument>(),
            SetterValue(from, target.Type) with { Evaluated = value },
        ];

        return
        [
            .. count is null ? [] : CallOf(count, view.Signatures.OfGetter(count), set.Receiver, [], at, view),
            .. CallOf(member, view.Signatures.OfSetter(member), again || count is not null ? set.Receiver?.Again() : set.Receiver, arguments, at, view),
        ];
    }

    private static ImmutableArray<Call> Swapping(SwapExpression node, BodyView view)
    {
        var uses = new List<Use>();
        var refused = new List<RowRefusal>();

        foreach(var side in new[] { node.Left, node.Right })
        {
            if(LenderOf(side, view) is { } lender)
            {
                refused.Add(new RowRefusal(RowReason.PendingTaskEscapes, side, lender));
            }
            else
            {
                uses.AddRange(Exchanged(side, view));
            }
        }

        return Running([Operand(node.Left, view), Operand(node.Right, view)], new Call { Uses = [.. uses], Refused = [.. refused] });
    }

    private static ImmutableArray<Call> Replacing(ReplaceExpression node, BodyView view)
    {
        var value = Operand(node.Value, view);
        var old = YieldedBy(node, view);

        if(LenderOf(node.Slot, view) is { } lender)
        {
            return [RefusedAt(RowReason.PendingTaskEscapes, node.Slot, lender, [.. old])];
        }

        if(Shares(value, node.Value, node.Slot.Type, view))
        {
            return [RefusedAt(RowReason.Shared, node.Value, Destination(node.Slot), [.. old])];
        }

        return Running(
            [value, Operand(node.Slot, view)],
            new Call { Uses = [.. Takes.By(value, UseAction.Move, node.Value, view), .. Exchanged(node.Slot, view)], Starts = old });
    }

    private static ImmutableArray<Use> Exchanged(Expression location, BodyView view)
    {
        var slot = Operand(location, view);

        return Takes.Location(slot, slot.As == StandsAs.Copy ? UseAction.Write : UseAction.Exchange, location, view);
    }
}