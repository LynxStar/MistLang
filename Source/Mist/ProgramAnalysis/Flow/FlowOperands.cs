using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Flow;

internal enum OperandUse
{
    Read,
    Format,
    Text,
    Allocate,
    StoreElement,
}

// Each occurrence requires normal completion of the whole prefix, including its conversion or store.
internal sealed record OperandAction(OperandUse Use, object Source, IMistType? Target = null, int? Position = null);

internal enum GuardResult
{
    True,
    False,
    Read,
    Payload,
    Format,
    AbsentText,
    Access,
    Absent,
    Skip,
}

internal sealed record GuardedValue(Expression Guard, GuardResult Positive, GuardResult Negative, Expression? Alternative = null, bool AlwaysPresent = false);

internal sealed partial class FlowContent
{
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

            case TupleLiteralExpression tuple when Ancestry.Unwrap(Close(tuple.Type)) is ITupleType shape:
                foreach(var (index, element) in tuple.Elements.Index())
                {
                    yield return new(OperandUse.Read, element, shape.ElementTypes.ElementAtOrDefault(index), index);
                }

                break;

            case ArrayLiteralExpression array:
                yield return new(OperandUse.Allocate, array);
                foreach(var write in result.Writes)
                {
                    yield return new(OperandUse.StoreElement, write.Incoming!, write.Destination.Type, write.Destination.Hops[^1].Position);
                }

                break;

            case ArrayCreationExpression array:
                yield return new(OperandUse.Read, array.Size);
                yield return new(OperandUse.Allocate, array);
                break;

            case StackallocExpression stack:
                yield return new(OperandUse.Read, stack.Size);
                yield return new(OperandUse.Allocate, stack);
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