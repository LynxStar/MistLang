using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

/// <summary>
/// Whether a value already failed and was reported, which makes any complaint about it a second complaint
/// about one mistake.
/// <para>
/// Keyed on <see cref="ErrorExpression"/> rather than on ErrorType because the two sentinels mean opposite
/// things -- IdentifierBinder.ReportUnresolved records the distinction, and an
/// <see cref="UnresolvedExpression"/> is the compiler being unfinished with nothing yet reported, which
/// must still reach the message it has not had. A value built ON a failed one is the same one mistake,
/// and stays in the model as what it is so that the rest of it is still analysed; a local is the value it
/// was bound from, through <see cref="Model.LocalVariable.IsFailed"/>, and a refused member access is
/// itself one, through <see cref="MemberAccessExpression.IsFailed"/>.
/// </para>
/// </summary>
internal static class PriorFailure
{
    public static bool InTypeSlot(IMistType? slot, bool enclosingTypeFailed)
    {
        return enclosingTypeFailed && ContainsErrorSlot(slot);
    }

    public static bool InTypeSlot(IMistType? slot, Expression source)
    {
        return ContainsErrorSlot(slot) && Of(source);
    }

    private static bool ContainsErrorSlot(IMistType? type)
    {
        return type switch
        {
            ErrorType => true,
            ITupleType tuple => tuple.ElementTypes.Any(ContainsErrorSlot),
            IUnionType union => union.Constituents.Any(ContainsErrorSlot),
            IFunctionType function => ContainsErrorSlot(function.ReturnType) || function.ParameterTypes.Any(ContainsErrorSlot),
            ConstructedType constructed => constructed.TypeArguments.Any(ContainsErrorSlot),
            _ => false,
        };
    }

    public static bool RejectedNewtype(IMistType type)
    {
        return type is Newtype { SourceRejected: true } or ConstructedType { Definition: Newtype { SourceRejected: true } };
    }

    public static bool Of(Expression value)
    {
        var operation = OperationFailure.Of(value);
        if(operation.Reported)
        {
            return true;
        }

        foreach(var input in operation.Inputs)
        {
            var failed = input.Role switch
            {
                FailureRole.PriorAndAnalysis or FailureRole.PriorOnly => Of(input.Value),
                FailureRole.ThroughResultSlot => InTypeSlot(value.Type, input.Value),
                _ => false,
            };

            if(failed)
            {
                return true;
            }
        }

        return false;
    }
}