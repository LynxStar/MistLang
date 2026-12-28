using System.Collections.Immutable;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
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
            Row.For<SwitchExpression>((node, view) => Either(node.Arms.Select(arm => Chosen(new ArmTransfer(arm, node), view))), (_, _, _) => []),
            Row.For<SwitchArm>((arm, view) => Surviving(arm, Chosen(new ArmTransfer(arm, null), view), view),
                (arm, step, view) => step.Kind == FlowStepKind.Run ? Arming(new ArmTransfer(arm, step.SelectionTarget ?? view.Taker(arm) as SwitchExpression), view) : []),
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

        return Running(taken, new Call { Uses = [.. uses], Starts = starts, Refused = [.. refused] }.Retaining(holder));
    }

    private static Stands Computed(CompoundAssignmentExpression node, BodyView view)
    {
        return view.IsOwnedValue(node.ResultType) ? Stands.Temporary(node) : Stands.Copy;
    }

    private static ImmutableArray<Call> Assigning(AssignmentExpression node, FlowStep step, BodyView view)
    {
        var write = SourceWrite.Of(node);
        if(StorageLocations.NotAssignable(write.Target) is not null)
        {
            var read = Operand(write.Value, view);

            return step.Kind == FlowStepKind.Run ? [] : Takes.After([read], new Call { Uses = Takes.By(read, UseAction.Read, write.Value, view) });
        }

        if(step.Kind == FlowStepKind.Run)
        {
            return Made(Takes.By(Operand(write.Target, view), UseAction.Read, write.Target, view));
        }

        var stores = Storing(write.Target, Operand(write.Value, view), write.Value, node, again: write.Coalescing, view);

        return [.. stores, .. RefuseAssignmentValue(node, view)];
    }

    // An assignment whose target Stage 5 refuses only reads its sides, a tuple literal's parts included, so that
    // refusal is its one complaint.
    private static bool InRefusedAssignment(Expression node, BodyView view)
    {
        return view.Taker(node) switch
        {
            (TupleLiteralExpression or ImplicitConversionExpression { Operator: null }) and Expression whole => InRefusedAssignment(whole, view),
            AssignmentExpression assignment => StorageLocations.NotAssignable(SourceWrite.Of(assignment).Target) is not null,
            _ => false,
        };
    }

    private static ImmutableArray<Call> Compounding(CompoundAssignmentExpression node, FlowStep step, BodyView view)
    {
        var write = SourceWrite.Of(node);
        if(step.Kind != FlowStepKind.Evaluate)
        {
            return step.Kind == FlowStepKind.Run ? Of(new FlowStep(FlowStepKind.Evaluate, write.Target), view) : [];
        }

        var computed = Computed(node, view);
        var operated = AppliedOperator.Of(node) is { Method: var called } applied
            ? CallOf(called, view.Signatures.Of(called), null, Arguments(applied.Operands, called.ParametersList, [], applied.Targets), node, view, new CallResult(node, node.ResultType))
            : Takes.After([Operand(write.Operand, view)]);
        var spent = computed.As == StandsAs.Temporary ? Dropped(computed, node.ResultType, node, view) : [];

        return [.. operated, .. Storing(write.Target, computed, write.Value, node, again: write.OldRead is not null, view), .. spent, .. RefuseAssignmentValue(node, view)];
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
            if(!view.InConstructor || SourcePlace.Of(target) is { OwnFieldTarget: false, OwnPropertyTarget: false }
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
            && (!view.InConstructor || again || !SourcePlace.Of(target).OwnPropertyTarget))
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
        Place? written = SourcePlace.Of(target) switch
        {
            { Local: { } local } => new Place(local),
            { Self: true } => BodyView.ThisPlace,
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
            return [new Call { Storage = new RestoreField(origin, new Place(alias), at), Uses = Takes.Location(slot, UseAction.Write, target, view) }];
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

        while(SourcePlace.Of(storage).Local is { IsRef: true, Parameter: null } alias
            && view.DeclarationOf(alias) is LocalDeclarationStatement { Initializer: { } referent }
            && (visited ??= []).Add(alias))
        {
            storage = Operands.Unwrapped(referent);
        }

        return ReferenceEquals(storage, written) ? null : storage;
    }

    private static object BoundStorage(Expression storage)
    {
        var place = SourcePlace.Of(storage);
        return (object?)place.Local?.Parameter ?? place.Property ?? place.Backing ?? place.Extension ?? StorageMember(storage) ?? storage;
    }

    private static object? StorageMember(Expression target)
    {
        var place = SourcePlace.Of(target);
        return (object?)place.Local ?? place.Field;
    }

    private static ImmutableArray<Call>? Setting(Expression target, Stands value, Expression from, object at, bool again, BodyView view)
    {
        var slot = AccessorSlot.Of(target);
        var member = slot.StorageCall(target);
        if(member is null || StorageLocations.ReturnedReference(target) is not null)
        {
            return null;
        }

        var receiver = slot.Receiver is { } source
            ? ReceiverOf(source, view, (target as MemberAccessExpression)?.BoundReceiverType)
            : ThisOf(slot.Property!.Modifiers.IsStatic, slot.Property.DeclaringType, target, view);

        var index = target as IndexExpression;
        var count = again || index is null ? null : new IndexCalls(index).FromEnd;
        List<CallArgument> arguments =
        [
            .. IndexArguments(index, member),
            new CallArgument(from, new Parameter("value", target.Type)) { Evaluated = value },
        ];

        return
        [
            .. count is null ? [] : CallOf(count, view.Signatures.OfGetter(count), receiver, [], at, view),
            .. CallOf(member, view.Signatures.OfSetter(member), again || count is not null ? receiver?.Again() : receiver, arguments, at, view),
        ];
    }

    private static ImmutableArray<Call> Swapping(SwapExpression node, BodyView view)
    {
        var sides = SourceWrite.Exchanges(node);
        var first = sides[0].Target;
        var second = sides[1].Target;
        if(RetainedField(first) || RetainedField(second))
        {
            return [RetainedRefusal(node, "retained storage must remain with its original holder")];
        }

        SwapSlots? change = null;
        if(RetainedSlot(first) || RetainedSlot(second))
        {
            if(ArrayPlace(first, view) is not { } source || ArrayPlace(second, view) is not { } target
                || (source != target && !(IsOwnedBacking(source, view) && IsOwnedBacking(target, view))))
            {
                return [RetainedRefusal(node, "the slots must have the same responsible holder to keep their retained leases")];
            }

            if(first is IndexExpression left && second is IndexExpression right && BorrowedElements.DisplacedLoan(left) is not null
                && StoragePlace(left.Receiver, view) is { } array)
            {
                change = new SwapSlots(view.Slots.Element(array, left, SlotProofKind.Lender),
                    view.Slots.Element(source == target ? array : target, right, SlotProofKind.Lender), node);
            }
        }

        var uses = new List<Use>();
        var refused = new List<RowRefusal>();

        foreach(var write in sides)
        {
            var side = write.Target;
            if(LenderOf(side, view) is { } lender)
            {
                refused.Add(EscapingTask(side, lender, "exchange"));
            }
            else
            {
                uses.AddRange(Exchanged(side, view));
            }
        }

        return Running([Operand(first, view), Operand(second, view)], new Call { Uses = [.. uses], Refused = [.. refused], Storage = change });
    }

    private static ImmutableArray<Call> Replacing(ReplaceExpression node, BodyView view)
    {
        var replacement = SourceWrite.Of(node);
        if(RetainedField(replacement.Target))
        {
            return [RetainedRefusal(node, "retained storage must remain with its original holder")];
        }

        if(replacement.Target is IndexExpression index && BorrowedElements.In(index.Receiver.Type))
        {
            if(replacement.Kind == WriteKind.TakeSource || StoragePlace(index.Receiver, view) is not { } holder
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
            if(UntrackedEntry(index.Type, replacement.Value, view))
            {
                return Made(write);
            }

            if(BorrowedElements.SelectLease(index.Type, replacement.Value) is not { } lease)
            {
                return [RetainedRefusal(replacement.Value, "the input must identify one qualified alternative")];
            }

            SlotProof? position = node.DisplacesLoan ? view.Slots.Element(holder, index, SlotProofKind.Lender) : null;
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

            return RetainIn(holder, replacement.Value, lease.Ownership, view, out var reason, position) is { } capture
                ? [new Call
                {
                    Uses = [.. write, capture],
                    Storage = position is { } proof ? new ReplaceSlot(proof, node, binding) : null,
                }]
                : [RetainedRefusal(replacement.Value, reason)];
        }

        var value = Operand(replacement.Value, view);
        var old = YieldedBy(node, view);

        if(LenderOf(replacement.Target, view) is { } lender)
        {
            return [RefusedAt(EscapingTask(replacement.Target, lender, "exchange"), [.. old])];
        }

        if(Shares(value, replacement.Value, replacement.Target.Type, view))
        {
            return [RefusedAt(SharingStorage(replacement.Value, replacement.Target, view), [.. old])];
        }

        var array = replacement.Target is IndexExpression { Indexer: null } slot ? StoragePlace(slot.Receiver, view) : null;
        return Running([value, Operand(replacement.Target, view)], new Call
        {
            Uses = [.. MoveTo(value, replacement.Value, view, "store", StorageName(replacement.Target, "in the slot of this exchange", view)), .. Exchanged(replacement.Target, view)],
            Starts = old,
            Storage = array is { } source && ResultIsUsed(node, view) ? new CarryLoans([source]) : null,
        }.Retaining(array is { } destination ? Destination(destination, view) : null));
    }

    private static ImmutableArray<Use> Exchanged(Expression location, BodyView view)
    {
        var slot = Operand(location, view);

        return Takes.Location(slot, slot.As == StandsAs.Copy ? UseAction.Write : UseAction.Exchange, location, view);
    }
}