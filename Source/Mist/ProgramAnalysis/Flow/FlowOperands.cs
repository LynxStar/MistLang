using System.Collections.Immutable;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Flow;

internal sealed partial class FlowContent
{
    private ImmutableArray<OperandAction> Captures(IReadOnlyList<SlotCapture> captures)
    {
        return [.. captures.Select(capture => new OperandAction(OperandUse.Capture, capture, Close(capture.Type)))];
    }

    public MemberType? Arithmetic { get; init; }

    private ValueAction? ValueOf(Expression expression)
    {
        ValueAction.Wrap wrap(Expression source, ResultTypes result, ResultCase selected)
        {
            var payload = result.PayloadType(selected);
            return new ValueAction.Wrap(source, payload, selected == ResultCase.Success,
                OptionalUnion.IsVoid(Close(source.Type)) && OptionalUnion.ContainsVoid(payload));
        }

        return expression switch
        {
            BinaryExpression binary when ResultTypes.Of(Close(binary.Type)) is { } checkedResult
                && CloneConversions.Backing(checkedResult.Success) is { } backing
                && Arithmetic?.MethodsList.Find(method => method.Name == OperatorBinder.CheckedName(binary.OperatorKind, backing.Type)) is { } helper =>
                new ValueAction.CheckedClone(helper, checkedResult.Success, checkedResult.Error),
            ResultConstructionExpression formed when ResultTypes.Of(Close(formed.Type)) is { } result =>
                wrap(formed.Payload, result, formed.Case),
            InvocationExpression { Method: { } factory } call when ResultTypes.Of(Close(call.Type)) is { } result
                && ResultTransfers.Source(call) is { } source =>
                wrap(source, result, factory.Name == "Success" ? ResultCase.Success : ResultCase.Failure),
            CastExpression { Operator.Modifiers.IsIntrinsic: true } cast when cast.Type.FullyQualifiedName == WellKnownTypes.Regex.FullyQualifiedName =>
                new ValueAction.RegexConversion(cast.Operand, true),
            ImplicitConversionExpression { Operator.Modifiers.IsIntrinsic: true } cast when cast.Operand.Type.FullyQualifiedName == WellKnownTypes.Regex.FullyQualifiedName =>
                new ValueAction.RegexConversion(cast.Operand, false),
            ResultIdentityExpression identity => new ValueAction.Identity(identity.Operand),
            ResultPropagationExpression propagation => new ValueAction.Propagate(propagation.Operand, propagation.ErrorValue, propagation.FailureReturn),
            AsExpression view => new ValueAction.View(view.Operand, Close(view.TargetType),
                view.Kind is AsConversionKind.Narrowing or AsConversionKind.UnionExtraction, view.Refinement),
            TypeLiteralExpression literal => new ValueAction.TypeObject(Close(literal.ReferencedType)),
            _ => null,
        };
    }

    private IEnumerable<OperandAction> Operands(Expression site, StepContent result)
    {
        switch(site)
        {
            case BinaryExpression { OperatorKind: BinaryOperatorKind.LogicalAnd or BinaryOperatorKind.LogicalOr }:
            case BinaryExpression when result.Runs is [{ Kind: RunKind.Operator, Member: Operator { IsSupplied: false } }, ..]:
                break;

            case BinaryExpression binary:
                var format = binary.OperatorKind is BinaryOperatorKind.Add or BinaryOperatorKind.Concatenate
                    && PurityJudge.DefinitionOf(Close(binary.Type)) is MemberType member
                    && member.FullyQualifiedName == WellKnownTypes.String.FullyQualifiedName;
                foreach(var (index, source) in new[] { binary.Left, binary.Right }.Index())
                {
                    var target = binary.ParameterTypes?.ElementAtOrDefault(index);
                    yield return format ? new(OperandUse.Format, source, Close(binary.Type))
                        : new(OperandUse.Read, source, target is null ? null : Close(target));
                }

                break;

            case InterpolatedStringExpression text:
                foreach(var part in text.Parts)
                {
                    yield return part is InterpolatedStringHole hole ? new(OperandUse.Format, hole.Expression, Close(text.Type))
                        : new(OperandUse.Text, part);
                }

                break;

            case AnonymousObjectExpression creation when Close(creation.Type) is AnonymousType anonymous:
                foreach(var (index, value) in creation.Values.Index())
                {
                    yield return new(OperandUse.Read, value, anonymous.Fields[index].Type, index);
                }

                break;

            case TupleLiteralExpression tuple when Ancestry.Unwrap(Close(tuple.Type)) is ITupleType shape:
                foreach(var (index, element) in tuple.Elements.Index())
                {
                    yield return new(OperandUse.Read, element, shape.ElementTypes.ElementAtOrDefault(index), index);
                }

                break;

            case RangeExpression range:
                if(range.Start is { } first)
                {
                    yield return new(OperandUse.Read, first, Position: 0);
                }

                if(range.End is { } last)
                {
                    yield return new(OperandUse.Read, last, Position: 1);
                }

                break;

            case TypeReferenceExpression reference when Close(reference.Type) is LiftedType { Value: TypePackValue pack }:
                yield return new(OperandUse.Allocate, reference);
                foreach(var (index, referent) in pack.Elements.Index())
                {
                    yield return new(OperandUse.StoreElement, new ValueAction.TypeObject(referent), Position: index);
                }

                break;

            case ArrayLiteralExpression array:
                yield return new(OperandUse.Allocate, array);
                foreach(var write in result.Writes)
                {
                    yield return new(OperandUse.StoreElement, write.Incoming!, write.Destination.Type, write.Destination.Hops[^1].Position);
                }

                break;

            case MemberAccessExpression or IndexExpression:
                foreach(var capture in Captures(SlotCapture.Of(site)))
                {
                    yield return capture;
                }

                break;

            case ArrayCreationExpression or StackallocExpression:
                var (elementType, size) = site switch
                {
                    ArrayCreationExpression heap => (heap.ElementType, heap.Size),
                    StackallocExpression stack => (stack.ElementType, stack.Size),
                    _ => throw new InvalidOperationException(),
                };
                foreach(var capture in SlotCapture.Of(site).Where(capture => capture.Initializer != size))
                {
                    yield return new(OperandUse.Capture, capture, Close(capture.Type));
                }

                yield return new(OperandUse.Read, size);
                yield return new(OperandUse.Allocate, site);
                if(Ancestry.Unwrap(Close(elementType)) is ConstructedType { Definition: StructType definition } closed)
                {
                    var written = Ancestry.Unwrap(elementType) as ConstructedType;
                    var slots = written is null ? RuntimeValues.StoredSlots(definition, closed)
                        : definition.TypeParametersList.Where(slot => slot.IsDependent && !slot.IsPack);
                    foreach(var slot in slots)
                    {
                        yield return new(OperandUse.Stamp, written?.TypeArguments[slot.Ordinal] ?? slot, slot);
                    }
                }

                break;
        }
    }

    public GuardedValue? Formatting(Expression site)
    {
        return OptionalUnion.IsOptional(PurityJudge.DefinitionOf(Close(site.Type)))
            ? new(site, GuardResult.Format, GuardResult.AbsentText) : null;
    }

    private GuardedValue? Choice(Expression site)
    {
        return site switch
        {
            BinaryExpression { OperatorKind: BinaryOperatorKind.LogicalAnd } both => new(both.Left, GuardResult.Read, GuardResult.False, both.Right),
            BinaryExpression { OperatorKind: BinaryOperatorKind.LogicalOr } either => new(either.Left, GuardResult.True, GuardResult.Read, either.Right),
            CoalesceExpression value => new(value.Left, GuardResult.Payload, GuardResult.Read, value.Right,
                TypeParameterOccurrences.In(value.Left.Type).Count > 0 && PurityJudge.DefinitionOf(Close(value.Left.Type)) is not (UnionType or TypeParameter or UnknownType)),
            MemberAccessExpression { IsConditional: true } access => Conditional(access.Receiver, site),
            InvocationExpression { Receiver: MemberAccessExpression { IsConditional: true } call } => Conditional(call.Receiver, site),
            _ => null,
        };
    }

    private GuardedValue Conditional(Expression receiver, Expression site)
    {
        return new(receiver, GuardResult.Access, OptionalUnion.IsVoid(PurityJudge.DefinitionOf(Close(site.Type))) ? GuardResult.Skip : GuardResult.Absent);
    }
}