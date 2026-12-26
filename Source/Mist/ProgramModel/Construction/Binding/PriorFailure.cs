using Mist.ProgramModel.Construction.Binding.Expressions;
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
        if(RejectedNewtype(value.Type))
        {
            return true;
        }

        return value switch
        {
            ErrorExpression error => error.IsReported,
            LocalReferenceExpression reference => reference.Local.IsFailed,
            LambdaExpression lambda => lambda.Parameters.Any(parameter => parameter.TypeIsFailed),
            InvocationExpression call => InTypeSlot(call.Type, (call.Signature?.SourceDeclaration ?? call.Signature)?.ReturnTypeIsFailed == true)
                || Of(call.Receiver) || EmptySpread.InOrder(call.Arguments, call.EmptySpreads).Any(Of),
            MethodGroupExpression group => (group.Candidates.Count > 0 && group.Candidates.All(LocalFunctionBinder.IsRejected))
                || (group.Receiver is { } receiver && Of(receiver)),
            MethodReferenceExpression reference => LocalFunctionBinder.IsRejected(reference.Method),
            FunctionReferenceExpression reference => LocalFunctionBinder.IsRejected(reference.Method) || (reference.Receiver is { } receiver && Of(receiver)),
            MemberAccessExpression access => access.IsFailed || StorageTypeIsFailed(access) || Of(access.Receiver),
            IndexExpression index => StorageTypeIsFailed(index) || Of(index.Receiver) || Of(index.Index),
            AssignmentExpression assignment => Of(assignment.Target) || Of(assignment.Value),
            CompoundAssignmentExpression compound => Of(compound.Target) || Of(compound.Value),
            ReplaceExpression replace => Of(replace.Slot),
            NewExpression creation => EmptySpread.InOrder(creation.Arguments, creation.EmptySpreads).Any(Of) || creation.Initializer.Any(entry => entry.IsTargetFailed || Of(entry.Value)),
            ImplicitConversionExpression conversion => Of(conversion.Operand),
            SpreadSourceExpression source => Of(source.Operand),
            SpreadSourceReadExpression read => Of(read.Source),
            ArrayLiteralExpression array => array.Elements.Any(Of),
            FlagsLiteralExpression flags => flags.Elements.Any(Of),
            FlagReadExpression read => Of(read.Receiver) || Of(read.Flags),
            FlagChangeExpression change => Of(change.Flags) || Of(change.On),
            SwitchExpression selection => Of(selection.Scrutinee)
                || selection.Arms.Any(arm => Of(arm.Result) || (arm.Guard is { } guard && Of(guard))),
            CoalesceExpression coalesce => InTypeSlot(coalesce.Type, coalesce.Left),
            UnaryExpression unary => Of(unary.Operand),
            BinaryExpression binary => Of(binary.Left) || Of(binary.Right),
            _ => StorageTypeIsFailed(value),
        };
    }

    private static bool StorageTypeIsFailed(Expression value)
    {
        return AssignmentTargets.HasFailedType(value) && ContainsErrorSlot(value.Type);
    }
}