using System.Collections.Immutable;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Ownership;

internal static partial class UsesTable
{
    internal static bool IsCloneCall(CloneExpression clone, BodyView view)
    {
        var source = Operand(clone.Source, view);
        var lentByCopy = SlotOf(clone, view) is { Parameter.Modifier: { Ownership: OwnershipKind.Borrowed, IsRef: false } };

        return source.As == StandsAs.Places && (lentByCopy || IsLeased(source, view));
    }

    private static Row[] Calls()
    {
        return
        [
            Row.For<LocalReferenceExpression>((node, view) => Held(node, node.Local, view), (node, _, view) => Reading(node, view)).PreservingGuardsOnEvaluation(),
            Row.For<ThisExpression>((node, view) => ReceiverStorage(node, node.Type, view), (_, _, _) => []).PreservingGuardsOnEvaluation(),
            Row.For<FieldReferenceExpression>(
                (node, view) => OfThis(node, node.Field, node.Field.Modifiers.IsStatic, (node.Field.StorageSource ?? node.Field).DeclaringType, view),
                (node, _, view) => Reading(node, view)).PreservingGuardsOnEvaluation(),
            Row.For<BackingFieldReferenceExpression>(
                (node, view) => OfThis(node, node.Property, node.Property.Modifiers.IsStatic, node.Property.DeclaringType, view),
                (node, _, view) => Reading(node, view)),
            Row.For<MemberAccessExpression>(Accessed, (node, _, view) => Accessing(node, view), PreservesMemberGuard),
            Row.For<PropertyReferenceExpression>(
                (node, view) => node.Property.IsProjectedStorage ? OfThis(node, node.Property, false, node.Property.DeclaringType, view) : Yielded(node, view),
                (node, _, view) => node.Property.IsProjectedStorage ? Reading(node, view) : CallOf(
                    node.Property, view.Signatures.OfGetter(node.Property), ThisOf(node.Property.Modifiers.IsStatic, node.Property.DeclaringType, node, view), [], node, view, Result(node))),
            Row.For<ExtensionPropertyAccessExpression>(
                Yielded,
                (node, _, view) => CallOf(node.Property, view.Signatures.OfGetter(node.Property), ReceiverOf(node.Receiver, view), [], node, view, Result(node))),
            Row.For<IndexExpression>(Indexed, (node, _, view) => Indexing(node, view),
                preservesGuards: (index, kind, _) => kind == FlowStepKind.Evaluate && index is { Indexer: null, FromEnd: null, Slice: null }),
            Row.For<ElementReadExpression>(ElementRead, (_, _, _) => []),
            Row.For<InvocationExpression>((call, view) => call.Method is { ReturnsWholeLoan: true } ? Stands.Nothing : Yielded(call, view), (node, _, view) => Invoking(node, view)),
            Row.For<NewExpression>(
                Yielded,
                (node, step, view) => step.Kind == Ran(node).Kind ? Constructing(node, view) : []),
            Row.For<ObjectInitializerAssignment>((_, _) => Stands.Nothing, (node, _, view) => Initializing(node, view)),
            Row.For<CloneExpression>(Cloned, (node, _, view) => CheckingCopy(node, view)),
            Row.For<ImplicitConversionExpression>(
                (node, view) => Converted(node, node.Operand, AppliedOperator.Of(node)?.Method as CastOperator, isConditional: false, view),
                (node, _, view) => Converting(node, node.Operand, AppliedOperator.Of(node)?.Method as CastOperator, isConditional: false, view),
                preservesGuards: (conversion, kind, _) => kind == FlowStepKind.Evaluate && conversion.Operator is null),
            Row.For<CastExpression>(
                (node, view) => Converted(node, node.Operand, AppliedOperator.Of(node)?.Method as CastOperator, node.IsConditional, view),
                (node, _, view) => Converting(node, node.Operand, AppliedOperator.Of(node)?.Method as CastOperator, node.IsConditional, view)),
            Row.For<AsExpression>(
                (node, view) => YieldsCopy(node, view) ? Stands.Copy : HandedOn(node.Operand, Tests(node, view), view),
                (node, _, view) => Tests(node, view) ? Testing(view, node.Operand) : []),
            Row.For<BinaryExpression>(
                Yielded,
                (node, _, view) => node switch
                {
                    _ when AppliedOperator.Of(node) is { Method: var called } applied => CallOf(called, view.Signatures.Of(called), null, Arguments(applied.Operands, called.ParametersList, [], applied.Targets), node, view, Result(node)),
                    { OperatorKind: BinaryOperatorKind.Equal or BinaryOperatorKind.NotEqual } => Testing(view, node.Left, node.Right),
                    _ => [],
                }, PreservesBinaryGuard),
            Row.For<UnaryExpression>(
                Yielded,
                (node, _, view) => AppliedOperator.Of(node) is { Method: var called } applied
                    ? CallOf(called, view.Signatures.Of(called), null, Arguments(applied.Operands, called.ParametersList, [], applied.Targets), node, view, Result(node))
                    : []),
        ];
    }

    private static bool PreservesMemberGuard(MemberAccessExpression access, FlowStepKind kind, BodyView view)
    {
        return SlotReads.IsLength(access)
            || (view.Taker(access) is InvocationExpression { Method: not null } invocation && ReferenceEquals(invocation.Receiver, access))
            || (kind == FlowStepKind.Evaluate && access.Member is FieldResult or MethodGroupResult);
    }

    private static bool PreservesBinaryGuard(BinaryExpression operation, FlowStepKind kind, BodyView view)
    {
        return operation is
        {
            Operator: null or { Modifiers.IsIntrinsic: true },
            OperatorKind: BinaryOperatorKind.LessThan or BinaryOperatorKind.LessThanOrEqual or BinaryOperatorKind.GreaterThan or BinaryOperatorKind.GreaterThanOrEqual,
        } || (kind == FlowStepKind.Evaluate && operation is { Operator: null, OperatorKind: BinaryOperatorKind.LogicalAnd or BinaryOperatorKind.LogicalOr });
    }

    private static CallResult Result(Expression node)
    {
        return new CallResult(node, node.Type);
    }

    private static bool IsLeaseName(Place place, BodyView view)
    {
        return !place.IsField && view.HolderOf(place) is Holder.Borrowed or Holder.Frozen or Holder.ReadonlyRef;
    }

    private static bool IsLeased(Stands stands, BodyView view)
    {
        return !stands.Leases.IsEmpty || stands.Places.Any(place => IsLeaseName(place, view));
    }

    private static bool HandsOwned(Stands stands, Expression value, BodyView view)
    {
        return stands.As is StandsAs.Places or StandsAs.Temporary && ForeignMembers.Moves(value, view.Clones);
    }

    private static bool YieldsCopy(Expression node, BodyView view)
    {
        return OwnedTypes.IsCopyable(node.Type, view.Clones);
    }

    private static bool Tests(AsExpression node, BodyView view)
    {
        return node.Kind is AsConversionKind.Narrowing or AsConversionKind.UnionExtraction || YieldsCopy(node, view);
    }

    private static ImmutableArray<Call> Testing(BodyView view, params Expression[] operands)
    {
        var tested = operands.Select(operand => Operand(operand, view)).ToList();

        return Takes.After(tested, [.. Made([.. tested.Zip(operands, (stands, operand) => Takes.By(stands, UseAction.Read, operand, view)).SelectMany(uses => uses)])]);
    }

    private static Stands HandedOn(Expression operand, bool tested, BodyView view)
    {
        var stands = Operand(operand, view);

        return tested ? stands with { First = [] } : stands;
    }

    private static ImmutableArray<Call> Invoking(InvocationExpression node, BodyView view)
    {
        var target = new CallTarget(node);
        var method = target.Selected;
        if(BorrowedElements.IsRelocation(method))
        {
            return Relocating(node, view);
        }

        var signature = method is null ? MemberSignature.Nothing : view.Signatures.Of(method);

        if(method is not null && TaskResult.IsDrop(method) && TaskResult.Dropped(node) is { } task)
        {
            ImmutableArray<object> named = Operands.Unwrapped(task) is LocalReferenceExpression { Local: var local } ? [local] : [];

            return CallOf(method, signature, ReceiverOf(task, view), [], node, view, Result(node), named);
        }

        var receiver = method switch
        {
            null => null,
            _ when target.Receiver is { } written => ReceiverOf(written, view, (node.Receiver as MemberAccessExpression)?.BoundReceiverType),
            { Modifiers.IsStatic: false, DeclaringBlock.Receiver: { } self } => new CallReceiver(Held(node, self, view), node, self.Type),
            { DeclaringType: null, DeclaringBlock: null } when signature.Level != ThisTier.None => new CallReceiver(Stands.Of(Named(node, BodyView.ThisPlace, view)), node, null),
            _ => ThisOf(method.Modifiers.IsStatic, method.DeclaringType, node, view),
        };
        var parameters = node.Parameters ?? (method is null ? node.ParameterTypes?.Select(type => new Parameter("", type)).ToList() : null);
        var arguments = Arguments(node.Arguments, parameters, node.WrittenRef, node.ParameterTypes, node.Signature?.SourceDeclaration?.ParametersList, node.Form);

        return [.. RequireStorage(node, view), .. CallOf(method, signature, receiver, arguments, node, view, Result(node))];
    }

    private static Stands Indexed(IndexExpression node, BodyView view)
    {
        return ArrayRead(node, view) != StoredRead.CopyOrAlias
            ? Field(node, Operand(node.Receiver, view), [Place.ArrayElements], node.Type, view)
            : StoredCopy(node, view, Yielded(node, view));
    }

    private static StoredRead ArrayRead(IndexExpression node, BodyView view)
    {
        if(node.Indexer is not null)
        {
            return StoredRead.CopyOrAlias;
        }

        var receiver = node.Receiver.Type;
        return view.ReadCondition is not null && Indexability.ArrayElement(receiver) is { } element && view.ReadsCopy(element)
            ? StoredRead.CopyOrAlias : OwnedTypes.ArrayRead(receiver, view.Clones);
    }

    private static ImmutableArray<Call> Indexing(IndexExpression node, BodyView view)
    {
        var read = ArrayRead(node, view);
        if(read != StoredRead.CopyOrAlias)
        {
            var permitted = view.Taker(node) switch
            {
                IsPatternExpression { Pattern: TypeTestPattern pattern } => PermitsOverwrite(pattern, view),
                Expression parent and not CompoundAssignmentExpression => SourceWrite.IsTarget(parent, node),
                _ => false,
            };

            if(permitted && !Lengths.IsRangeSlice(node))
            {
                return Made(Takes.Location(Operand(node, view), UseAction.Read, node, view));
            }

            return read == StoredRead.Lease
                ? [RetainedRefusal(node, "this access would expose or replace an element lease")]
                : [RefusedAt(RowReason.ArrayElementAccess, node, node.Receiver.Type)];
        }

        var members = new IndexCalls(node);
        var member = members.Storage;
        var index = IndexArguments(node, member);

        var calls = Counted(ReceiverOf(node.Receiver, view), members.Count, member, index, node, view, Result(node));
        return TracksStorage(node.Type) ? [.. calls, .. Reading(node, view)] : calls;
    }

    private static List<CallArgument> IndexArguments(IndexExpression? node, object? member)
    {
        return node is not null && member is Indexer indexer && ArgumentInput.IndexParameter(indexer) is { } parameter
            ? [new CallArgument(node.Index, parameter)] : [];
    }

    private static ImmutableArray<Call> Constructing(NewExpression node, BodyView view)
    {
        if(BorrowedElements.In(node.Type) && Indexability.ArrayElement(node.Type) is { } element
            && (node.Arguments is not [LambdaExpression { Result: { } result }] || !UntrackedEntry(element, result, view)))
        {
            return [RetainedRefusal(node, "an array initializer cannot supply a retained loan")];
        }

        var made = ConstructionCalls.StorageOwner(node);
        var signature = made is null ? MemberSignature.Nothing : view.Signatures.Of(made);

        return CallOf(made, signature, null, Arguments(node.Arguments, node.Constructor?.ParametersList, node.WrittenRef, node.ParameterTypes, form: node.Form), node, view, Result(node));
    }

    private static ImmutableArray<Call> Initializing(ObjectInitializerAssignment node, BodyView view)
    {
        if(view.Taker(node) is not NewExpression creation)
        {
            return [];
        }

        var made = new CallReceiver(Yielded(creation, view), creation, creation.Type);

        var entry = new SourceInitializer(node);
        if(entry.Collection)
        {
            return entry.Add is { ParametersList.Count: > 0 } add
                ? CallOf(add, view.Signatures.Of(add), made,
                    Arguments([entry.Value], add.ParametersList, [], node.AddParameterTypes, add.SourceDeclaration?.ParametersList, node.AddForm), node, view)
                : [];
        }

        if(entry.Member is Property property)
        {
            return CallOf(property, view.Signatures.OfSetter(property), made, [new CallArgument(entry.Value, new Parameter("value", property.Type))], node, view);
        }

        if(entry.Member is not Field field)
        {
            return [];
        }

        var value = Operand(entry.Value, view);
        var slot = Field(node, made.Stands, LocalStoragePath.Keys(creation.Type, field), field.Type, view);

        if(!HandsOwned(value, entry.Value, view))
        {
            return slot.As == StandsAs.Copy && !slot.Places.IsEmpty ? [new Call { Uses = Takes.Location(slot, UseAction.Write, node, view) }] : [];
        }

        return OwnedTypes.IsOwnedType(field.Type, view.Clones)
            ? Takes.After([value], new Call { Uses = [.. MoveTo(value, entry.Value, view, "store", $"in '{field.Name}'"), .. Takes.Location(slot, UseAction.Replace, node, view)] })
            : [new Call { Refused = [new RowRefusal(RowReason.Shared, entry.Value, field, ValueName: ReportOperand.Name(entry.Value))] }];
    }

    private static ImmutableArray<Call> CheckingCopy(CloneExpression node, BodyView view)
    {
        return node.CopiesOwnedFields && IsCloneCall(node, view) && !view.Clones.Judge(node.Type).IsClonable && OwnedStructCopies.Of(node.Type, view.Clones).Refusal is { } refusal
            ? [RefusedAt(RowReason.OwnedStructCopyUnavailable, node, refusal)]
            : [];
    }

    private static Stands Cloned(CloneExpression node, BodyView view)
    {
        var source = Operand(node.Source, view);

        return IsCloneCall(node, view)
            ? Stands.Temporary(node) with { First = [.. source.First, Copying(source, node.Source, CopyCalls.OfOperand(node.Source.Type), node, view)] }
            : source;
    }

    private static Call Copying(Stands source, Expression from, Method? clone, object copy, BodyView view)
    {
        var declared = clone is null ? MemberSignature.Nothing : view.Signatures.Of(clone);
        var signature = declared.Level == ThisTier.None ? declared with { Level = ThisTier.ReadonlyRef } : declared;

        return CallOf(clone, signature, new CallReceiver(source, from, null).Again(), [], copy, view)[^1] with { Starts = [new Place(copy)] };
    }

    private static Stands Converted(Expression node, Expression operand, CastOperator? called, bool isConditional, BodyView view)
    {
        if(called is not null)
        {
            return Yielded(node, view);
        }

        if(YieldsCopy(node, view))
        {
            return Stands.Copy;
        }

        return SharesOwned(node, operand, view) ? Stands.Nothing : HandedOn(operand, isConditional, view);
    }

    private static ImmutableArray<Call> Converting(Expression node, Expression operand, CastOperator? called, bool isConditional, BodyView view)
    {
        var stands = Operand(operand, view);
        var tests = isConditional || (called is null && YieldsCopy(node, view));
        var test = tests ? Made(Takes.By(stands, UseAction.Read, operand, view)) : [];

        if(called is null)
        {
            ImmutableArray<Call> shared = SharesOwned(node, operand, view) ? [new Call { Refused = [Sharing(operand, node.Type, node.Type, view)] }] : [];

            return tests ? Takes.After([stands], [.. test, .. shared]) : shared;
        }

        if(called is { CopiesClone: false, ClonesThrough: null })
        {
            var calls = CallOf(called, view.Signatures.Of(called), null, [new CallArgument(operand, called.SourceParameter)], node, view, Result(node));

            return [.. calls[..^1], .. test, calls[^1]];
        }

        if(!HandsOwned(stands, operand, view))
        {
            return Takes.After([stands], [.. test]);
        }

        var moves = OwnedTypes.IsValue(OwnedTypes.Unwrapped(operand.Type)) && !IsLeased(stands, view);
        var copy = moves
            ? new Call { Uses = MoveTo(stands, operand, view, "store", "in the result of this conversion"), Starts = [new Place(node)] }
            : Copying(stands, operand, called.ClonesThrough ?? CopyCalls.OfOperand(operand.Type), node, view);

        return Takes.After([stands], [.. test, copy]);
    }

    private static bool SharesOwned(Expression node, Expression operand, BodyView view)
    {
        return node.Type is not ErrorType && !OwnedTypes.IsOwnedType(node.Type, view.Clones) && !YieldsCopy(node, view)
            && HandsOwned(Operand(operand, view), operand, view)
            && !(SlotOf(node, view) is { Member: var member } && ForeignMembers.Is(member));
    }
}