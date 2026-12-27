using System.Collections.Immutable;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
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
            Row.For<ReplaceExpression>((node, view) => node.DisplacesLoan ? Stands.Nothing : Yielded(node, view), (node, _, view) => Replacing(node, view)),
            Row.For<ResultIdentityExpression>((node, view) => Operand(node.Operand, view), (_, _, _) => []),
            Row.For<SpreadExpression>((node, view) => Operand(node.Operand, view), (_, _, _) => []),
            Row.For<SpreadSourceExpression>((node, view) => Operand(node.Operand, view), (_, _, _) => []),
            Row.For<SpreadSourceReadExpression>((node, view) => Operand(node.Source, view) with { First = [] }, (_, _, _) => []),
            Row.For<ResultPropagationExpression>(
                (node, view) => view.IsOwnedValue(node.Type) ? Operand(node.Operand, view) with { First = [] } : Stands.Copy,
                (node, _, view) => Testing(view, node.Operand)),
            Row.For<ResultConstructionExpression>((_, _) => Stands.Copy, (node, _, view) => Gathering([node.Payload], _ => null, UseAction.Move, [], view, "in a result")),
            Row.For<CoalesceExpression>(
                (node, view) => Either([Operand(node.Left, view) with { First = [] }, Operand(node.Right, view)]),
                (node, _, view) => Testing(view, node.Left)),
            Row.For<SwitchExpression>((node, view) => Either(node.Arms.Select(arm => Chosen(arm, view))), (_, _, _) => []),
            Row.For<SwitchArm>(Surviving, (node, step, view) => step.Kind == FlowStepKind.Run ? Arming(node, view) : []),
            Row.For<TupleLiteralExpression>(Yielded, GatheringTuple),
            Row.For<ArrayLiteralExpression>(Yielded, (node, _, view) => ArrayEntries(node, view)),
            Row.For<FlagChangeExpression>((_, _) => Stands.Copy, (node, _, view) => Gathering([node.Flags, node.On], _ => null, UseAction.Read, [], view)),
            Row.For<FlagReadExpression>((_, _) => Stands.Copy, (node, _, view) => Gathering([node.Receiver, node.Flags], _ => null, UseAction.Read, [], view)),
            Row.For<FlagsLiteralExpression>((_, _) => Stands.Copy, (node, _, view) => Gathering(node.Elements, _ => null, UseAction.Read, [], view)),
            Row.For<AnonymousObjectExpression>((_, _) => Stands.Copy, (node, _, view) => Gathering(node.Values, _ => (RowReason.Shared, node.Type), UseAction.Move, [], view, "in an anonymous object")),
            Row.For<DefaultExpression>(Yielded, (node, _, view) => Gathering([], _ => null, UseAction.Move, YieldedBy(node, view), view)),
            Row.For<InterpolatedStringExpression>(
                (_, _) => Stands.Copy,
                (node, _, view) => [.. node.Parts.OfType<InterpolatedStringHole>().SelectMany(hole => Of(new FlowStep(FlowStepKind.Evaluate, hole), view))]),
            Row.For<InterpolatedStringHole>(
                (_, _) => Stands.Copy,
                (node, _, view) => Gathering([node.Expression], _ => (RowReason.ClrMemberOnOwnedValue, ImplicitClrUse.Formatting), UseAction.Read, [], view)),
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

    private static RowRefusal Sharing(Expression value, object? destination, IMistType type, BodyView view)
    {
        return new RowRefusal(RowReason.Shared, value, destination, HandedType(value, view), type, ReportOperand.Name(value));
    }

    private static IMistType HandedType(Expression value, BodyView view)
    {
        return view.IsOwnedValue(value.Type) ? value.Type : Operands.Selected(value).FirstOrDefault(leaf => view.IsOwnedValue(leaf.Type))?.Type ?? value.Type;
    }

    private static bool Shares(Stands value, Expression from, IMistType? destination, BodyView view)
    {
        return HandsOwned(value, from, view) && destination is not (null or ErrorType) && !OwnedTypes.IsOwnedType(destination, view.Clones);
    }

    private static ImmutableArray<Call> GatheringTuple(TupleLiteralExpression node, FlowStep _, BodyView view)
    {
        if(InRefusedAssignment(node, view))
        {
            return Gathering(node.Elements, _ => null, UseAction.Read, YieldedBy(node, view), view);
        }

        return Gathering(node.Elements, index => SharedElement(node, index, view) is { } element ? (RowReason.Shared, element) : null, UseAction.Move, YieldedBy(node, view), view, "in a tuple");
    }

    private static IMistType? SharedElement(TupleLiteralExpression node, int index, BodyView view)
    {
        return Inner(node.Type) is ITupleType tuple && index < tuple.ElementTypes.Count
            && Shares(Operand(node.Elements[index], view), node.Elements[index], tuple.ElementTypes[index], view) ? tuple.ElementTypes[index] : null;
    }

    private static ImmutableArray<Call> Gathering(IReadOnlyList<Expression> values, Func<int, (RowReason Reason, object? Subject)?> refuses, UseAction action, ImmutableArray<Place> starts, BodyView view, string? destination = null, RetainedDestination? holder = null)
    {
        var taken = new List<Stands>();
        var uses = new List<Use>();
        var refused = new List<RowRefusal>();

        for(var index = 0; index < values.Count; index++)
        {
            var from = values[index];
            var value = Operand(from, view);

            if(HandsOwned(value, from, view) && refuses(index) is { } reason)
            {
                refused.Add(new RowRefusal(reason.Reason, from, reason.Subject, HandedType(from, view), reason.Subject as IMistType, ReportOperand.Name(from)));
                continue;
            }

            taken.Add(value);
            uses.AddRange(destination is null ? Takes.By(value, action, from, view) : MoveTo(value, from, view, "store", destination));
        }

        return Running(taken, new Call { Uses = [.. uses], Starts = starts, Destination = holder, Refused = [.. refused] });
    }

    private static Stands Computed(CompoundAssignmentExpression node, BodyView view)
    {
        return view.IsOwnedValue(node.ResultType) ? Stands.Temporary(node) : Stands.Copy;
    }

    private static ImmutableArray<Call> Assigning(AssignmentExpression node, FlowStep step, BodyView view)
    {
        if(StorageLocations.NotAssignable(node.Target) is not null)
        {
            var read = Operand(node.Value, view);

            return step.Kind == FlowStepKind.Run ? [] : Takes.After([read], new Call { Uses = Takes.By(read, UseAction.Read, node.Value, view) });
        }

        if(step.Kind == FlowStepKind.Run)
        {
            return Made(Takes.By(Operand(node.Target, view), UseAction.Read, node.Target, view));
        }

        var stores = Storing(node.Target, Operand(node.Value, view), node.Value, node, again: node.IsCoalescing, view);

        return [.. stores, .. RefuseAssignmentValue(node, view)];
    }

    // An assignment whose target Stage 5 refuses only reads its sides, a tuple literal's parts included, so that
    // refusal is its one complaint.
    private static bool InRefusedAssignment(Expression node, BodyView view)
    {
        return view.Taker(node) switch
        {
            (TupleLiteralExpression or ImplicitConversionExpression { Operator: null }) and Expression whole => InRefusedAssignment(whole, view),
            AssignmentExpression assignment => StorageLocations.NotAssignable(assignment.Target) is not null,
            _ => false,
        };
    }

    private static ImmutableArray<Call> Compounding(CompoundAssignmentExpression node, FlowStep step, BodyView view)
    {
        if(step.Kind != FlowStepKind.Evaluate)
        {
            return step.Kind == FlowStepKind.Run ? Of(new FlowStep(FlowStepKind.Evaluate, node.Target), view) : [];
        }

        var computed = Computed(node, view);
        var operated = node.Operator is { } called
            ? CallOf(called, view.Signatures.Of(called), null, Arguments([node.Target, node.Value], called.ParametersList, [], node.ParameterTypes), node, view, new CallResult(node, node.ResultType))
            : Takes.After([Operand(node.Value, view)]);
        var spent = computed.As == StandsAs.Temporary ? Dropped(computed, node.ResultType, node, view) : [];

        return [.. operated, .. Storing(node.Target, computed, node, node, again: true, view), .. spent, .. RefuseAssignmentValue(node, view)];
    }

    private static Stands AssignmentOperand(Expression node, BodyView view)
    {
        return RestrictedValueTypes.Contains(node.Type, view.Clones) ? Stands.Nothing : Stands.Copy;
    }

    private static ImmutableArray<Call> RefuseAssignmentValue(Expression node, BodyView view)
    {
        return ResultIsUsed(node, view) && RestrictedValueTypes.Contains(node.Type, view.Clones)
            ? [RefusedAt(new RowRefusal(RowReason.AssignmentValueUsed, node, ValueType: node.Type))]
            : [];
    }

    private static ImmutableArray<Call> Storing(Expression target, Stands value, Expression from, object at, bool again, BodyView view)
    {
        if(Operands.Unwrapped(from) is InvocationExpression resize && BorrowedElements.IsRelocation(resize.Method))
        {
            return [];
        }

        if(BorrowedElements.StoredType(target) is { } type && BorrowedElements.Lease(type) is { } stored)
        {
            var alternative = BorrowedElements.IsOtherAlternative(type, from);
            if(!view.InConstructor || target is not (FieldReferenceExpression or PropertyReferenceExpression or MemberAccessExpression { Receiver: ThisExpression })
                || at is not AssignmentExpression { IsCoalescing: false } assignment || ResultIsUsed(assignment, view))
            {
                return [RetainedRefusal(target, "a captured field requires a constructor assignment on this receiver")];
            }

            var write = Operand(target, view).Places.Select(place => new Use(place, view.This, UseAction.Write, target));
            if(alternative)
            {
                return [new Call { Uses = [.. write] }];
            }

            return RetainIn(BodyView.ThisPlace, from, stored.Ownership, view, out var reason) is { } capture
                ? [new Call { Uses = [capture, .. write] }]
                : [RetainedRefusal(from, reason)];
        }

        if(BorrowedElements.DirectStorage(target) is Property && view.IsOwnedValue(target.Type)
            && (!view.InConstructor || again || target is not (PropertyReferenceExpression or MemberAccessExpression { Receiver: ThisExpression })))
        {
            return [RefusedAt(RowReason.ProjectedPropertyOverwrite, target, null)];
        }

        if(target is IndexExpression retained && BorrowedElements.In(retained.Receiver.Type))
        {
            return at is AssignmentExpression { IsCoalescing: false } assignment && !ResultIsUsed(assignment, view)
                ? CaptureElement(retained, from, view)
                : [RetainedRefusal(target, "a retained store must be a simple assignment statement")];
        }

        if(target is IndexExpression { Indexer: null } index && OwnedTypes.DroppableArrayElement(index.Receiver.Type, view.Clones) is not null)
        {
            return at is AssignmentExpression { IsCoalescing: false } assignment && !ResultIsUsed(assignment, view)
                && index.Type is UnionType
                ? FillTrackedElement(index, from, value, view)
                : [RefusedAt(RowReason.ArrayElementAccess, index, index.Receiver.Type)];
        }

        if(LenderOf(target, view) is { } lender)
        {
            return [RefusedAt(EscapingTask(target, lender, "assign"))];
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

        if(written is { } name && IsLeaseName(name, view)
            && (slot.As == StandsAs.Places || LendingConvention.LocatedStruct(target.Type) || (LendingConvention.Located(target.Type) && HoldsLease(name.Root, view))))
        {
            return [RefusedAt(new RowRefusal(RowReason.LeaseNameAssigned, target, Holder: view.HolderOf(name)))];
        }

        if(Shares(value, from, target.Type, view))
        {
            return [RefusedAt(SharingStorage(from, target, view))];
        }

        if(at is AssignmentExpression { IsCoalescing: false } assignmentToField && !ResultIsUsed(assignmentToField, view)
            && slot.Places is [{ IsField: true } origin] && Operands.Unwrapped(from) is LocalReferenceExpression { Local: var alias }
            && alias.Parameter is null && view.TierOf(alias) == Holder.Borrowed && OwnedTypes.IsReferenceStorage(target.Type) && view.IsOwnedValue(target.Type))
        {
            return [new Call { ReturnToField = (origin, new Place(alias), at), Uses = Takes.Location(slot, UseAction.Write, target, view) }];
        }

        if(!view.InConstructor && RetainedField(target))
        {
            return [RetainedRefusal(target, "retained storage must remain with its original holder")];
        }

        var stores = slot.As == StandsAs.Copy
            ? Takes.Location(slot, UseAction.Write, target, view)
            : [.. Takes.Location(slot, UseAction.Replace, target, view), .. slot.Places.IsEmpty ? [] : DropReads(target.Type, at, view, slot.Places)];

        return Running([slot, value], new Call { Uses = [.. MoveTo(value, from, view, "store", StorageName(target, "in the target of this assignment", view)), .. stores] });
    }

    private static string StorageName(Expression target, string unnamed, BodyView view)
    {
        var storage = AliasedStorage(target, view) ?? target;

        return ReportOperand.Name(storage) is { } name ? $"in '{name}'" : unnamed;
    }

    private static RowRefusal SharingStorage(Expression value, Expression target, BodyView view)
    {
        var row = Sharing(value, StorageMember(Operands.Unwrapped(target)) ?? target.Type, target.Type, view);
        var aliased = AliasedStorage(target, view);

        return aliased is null ? row : row with { ReportDestination = BoundStorage(aliased), TargetType = aliased.Type };
    }

    private static Expression? AliasedStorage(Expression target, BodyView view)
    {
        var written = Operands.Unwrapped(target);
        var storage = written;
        HashSet<LocalVariable>? visited = null;

        while(storage is LocalReferenceExpression { Local: { IsRef: true, Parameter: null } alias }
            && view.DeclarationOf(alias) is LocalDeclarationStatement { Initializer: { } referent }
            && (visited ??= []).Add(alias))
        {
            storage = Operands.Unwrapped(referent);
        }

        return ReferenceEquals(storage, written) ? null : storage;
    }

    private static object BoundStorage(Expression storage)
    {
        return storage switch
        {
            LocalReferenceExpression { Local.Parameter: { } parameter } => parameter,
            PropertyReferenceExpression property => property.Property,
            BackingFieldReferenceExpression backing => backing.Property,
            MemberAccessExpression { Member: PropertyResult property } => property.Property,
            ExtensionPropertyAccessExpression property => property.Property,
            _ => StorageMember(storage) ?? storage,
        };
    }

    private static object? StorageMember(Expression target)
    {
        return target switch
        {
            LocalReferenceExpression { Local: var local } => local,
            FieldReferenceExpression { Field: var field } => field,
            MemberAccessExpression { Member: FieldResult { Field: var field } } => field,
            _ => null,
        };
    }

    private static ImmutableArray<Call>? Setting(Expression target, Stands value, Expression from, object at, bool again, BodyView view)
    {
        (object? Member, CallReceiver? Receiver) set = target switch
        {
            MemberAccessExpression { Member: PropertyResult { Property.IsProjectedStorage: false } found } access => (found.Property, ReceiverOf(access.Receiver, view, access.BoundReceiverType)),
            PropertyReferenceExpression { Property: { IsProjectedStorage: false } named } => (named, ThisOf(named.Modifiers.IsStatic, named.DeclaringType, target, view)),
            ExtensionPropertyAccessExpression extension => (extension.Property, ReceiverOf(extension.Receiver, view)),
            IndexExpression indexed => (ForeignMembers.IndexerOf(indexed), ReceiverOf(indexed.Receiver, view)),
            _ => (null, null),
        };

        if(set.Member is not { } member || StorageLocations.ReturnedReference(target) is not null)
        {
            return null;
        }

        var index = target as IndexExpression;
        var count = again ? null : index?.FromEnd?.Count;
        List<CallArgument> arguments =
        [
            .. index is not null && member is Indexer { ParametersList: [var position, ..] } ? [IndexArgument(index, position)] : Array.Empty<CallArgument>(),
            new CallArgument(from, new Parameter("value", target.Type)) { Evaluated = value },
        ];

        return
        [
            .. count is null ? [] : CallOf(count, view.Signatures.OfGetter(count), set.Receiver, [], at, view),
            .. CallOf(member, view.Signatures.OfSetter(member), again || count is not null ? set.Receiver?.Again() : set.Receiver, arguments, at, view),
        ];
    }

    private static ImmutableArray<Call> Swapping(SwapExpression node, BodyView view)
    {
        if(RetainedField(node.Left) || RetainedField(node.Right))
        {
            return [RetainedRefusal(node, "retained storage must remain with its original holder")];
        }

        if((RetainedSlot(node.Left) || RetainedSlot(node.Right)) && !SameStorageHolder(node.Left, node.Right, view))
        {
            return [RetainedRefusal(node, "the slots must have the same responsible holder to keep their retained leases")];
        }

        var uses = new List<Use>();
        var refused = new List<RowRefusal>();

        foreach(var side in new[] { node.Left, node.Right })
        {
            if(LenderOf(side, view) is { } lender)
            {
                refused.Add(EscapingTask(side, lender, "exchange"));
            }
            else
            {
                uses.AddRange(Exchanged(side, view));
            }
        }

        var change = node.Left is IndexExpression left && node.Right is IndexExpression right
            && BorrowedElements.DisplacedLoan(left) is not null && StoragePlace(left.Receiver, view) is { } array
            ? new SlotChange(array, SlotNumber(left, view), node, Swap: true, Other: SlotNumber(right, view)) : null;
        return Running([Operand(node.Left, view), Operand(node.Right, view)], new Call { Uses = [.. uses], Refused = [.. refused], SlotChange = change });
    }

    private static ImmutableArray<Call> Replacing(ReplaceExpression node, BodyView view)
    {
        if(RetainedField(node.Slot))
        {
            return [RetainedRefusal(node, "retained storage must remain with its original holder")];
        }

        if(node.Slot is IndexExpression index && BorrowedElements.In(index.Receiver.Type))
        {
            if(node.IsTake || StoragePlace(index.Receiver, view) is not { } holder
                || (ResultIsUsed(node, view) && !node.DisplacesLoan))
            {
                return [RetainedRefusal(node, "the displaced element lease cannot leave its array")];
            }

            if(index.Type is UnionType union && union.Constituents.Any(part => part is not IQualifiedType
                && (view.IsOwnedValue(part) || LocalLifetimes.RunsKnownRelevantDrop(view.Graphs, part) || TaskResult.Awaits(part))))
            {
                return [RetainedRefusal(node, "the displaced alternative may carry an owning obligation")];
            }

            var write = Takes.Location(Operand(index, view), UseAction.Write, index, view);
            if(UntrackedEntry(index.Type, node.Value, view))
            {
                return Made(write);
            }

            if(BorrowedElements.SelectLease(index.Type, node.Value) is not { } lease)
            {
                return [RetainedRefusal(node.Value, "the input must identify one qualified alternative")];
            }

            var position = node.DisplacesLoan ? SlotNumber(index, view) : null;
            Place? binding = null;
            if(ResultIsUsed(node, view))
            {
                if(view.Taker(node) is not LocalDeclarationStatement { Local: { IsRef: false } local }
                    || view.TierOf(local) != Holder.Borrowed || !OwnedTypes.IsReferenceStorage(node.Type))
                {
                    return [RetainedRefusal(node, "the displaced loan requires a borrowed binding of its reference type")];
                }

                binding = new Place(local);
            }

            return RetainIn(holder, node.Value, lease.Ownership, view, out var reason, position) is { } capture
                ? [new Call
                {
                    Uses = [.. write, capture],
                    SlotChange = node.DisplacesLoan ? new SlotChange(holder, position, node, binding) : null,
                }]
                : [RetainedRefusal(node.Value, reason)];
        }

        var value = Operand(node.Value, view);
        var old = YieldedBy(node, view);

        if(LenderOf(node.Slot, view) is { } lender)
        {
            return [RefusedAt(EscapingTask(node.Slot, lender, "exchange"), [.. old])];
        }

        if(Shares(value, node.Value, node.Slot.Type, view))
        {
            return [RefusedAt(SharingStorage(node.Value, node.Slot, view), [.. old])];
        }

        var array = node.Slot is IndexExpression { Indexer: null } slot ? StoragePlace(slot.Receiver, view) : null;
        return Running([value, Operand(node.Slot, view)], new Call
        {
            Uses = [.. MoveTo(value, node.Value, view, "store", StorageName(node.Slot, "in the slot of this exchange", view)), .. Exchanged(node.Slot, view)],
            Starts = old,
            Destination = array is { } destination ? Destination(destination, view) : null,
            MayCarryFrom = array is { } source && ResultIsUsed(node, view) ? [source] : [],
        });
    }

    private static ImmutableArray<Use> Exchanged(Expression location, BodyView view)
    {
        var slot = Operand(location, view);

        return Takes.Location(slot, slot.As == StandsAs.Copy ? UseAction.Write : UseAction.Exchange, location, view);
    }
}