using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal sealed class BoundFailureView : IFailureView
{
    public static readonly FailureProvenance Provenance = new(new BoundFailureView(), ErrorType.Instance, UnknownType.Instance);

    public bool IsSourceRejected(IMistType candidate)
    {
        return candidate is Newtype { SourceRejected: true };
    }

    public BoundOperation Read(IFailureValue value)
    {
        return (Expression)value switch
        {
            ErrorExpression error => Declared(OperationShape.RetainedError, error.Children, error.IsReported),
            LocalReferenceExpression reference => Declared(
                OperationShape.LocalRead, reference.Local.FailureSource is { } source ? [source] : [], reference.Local.IsFailed),
            LambdaExpression lambda => new(
                OperationShape.Lambda, [], lambda.Parameters.Count, lambda.Parameters.Count(parameter => parameter.TypeIsFailed), false),
            InvocationExpression call => Dispatched(new(
                OperationShape.Invocation, [call.Receiver, .. EmptySpread.InOrder(call.Arguments, call.EmptySpreads)], 0, 0,
                (call.Signature?.SourceDeclaration ?? call.Signature)?.ReturnTypeIsFailed == true), call.Method),
            MethodGroupExpression group => new(
                OperationShape.MethodGroup, Present(group.Receiver), group.Candidates.Count, group.Candidates.Count(LocalFunctionBinder.IsRejected), false),
            MethodReferenceExpression reference => Declared(OperationShape.MethodReference, [], LocalFunctionBinder.IsRejected(reference.Method)),
            FunctionReferenceExpression reference => Dispatched(Declared(
                OperationShape.FunctionReference, Present(reference.Receiver), LocalFunctionBinder.IsRejected(reference.Method)), reference.Method),
            MemberAccessExpression access => new BoundOperation(
                OperationShape.MemberAccess, [access.Receiver], 1, access.IsFailed ? 1 : 0, AssignmentTargets.HasFailedType(access))
                .Reaching(access.Member, access.IsConditional),
            IndexExpression index => Stored(OperationShape.Index, index, [index.Receiver, .. EmptySpread.InOrder(index.Arguments, index.EmptySpreads)]),
            AssignmentExpression assignment => Plain(OperationShape.Assignment, [assignment.Target, assignment.Value]),
            CompoundAssignmentExpression compound => Plain(OperationShape.CompoundAssignment, [compound.Target, compound.Value]),
            ReplaceExpression replace => Plain(OperationShape.Replace, [replace.Slot, replace.Value]),
            NewExpression creation => new(
                OperationShape.Creation,
                [.. EmptySpread.InOrder(creation.Arguments, creation.EmptySpreads), .. creation.Initializer.Select(entry => entry.Value)],
                creation.Initializer.Count, creation.Initializer.Count(entry => entry.IsTargetFailed), false),
            ImplicitConversionExpression conversion => Plain(OperationShape.ImplicitConversion, [conversion.Operand]),
            SpreadSourceExpression source => Plain(OperationShape.SpreadSource, [source.Operand]),
            SpreadSourceReadExpression read => Plain(OperationShape.SpreadSourceRead, [read.Source]),
            ArrayLiteralExpression array => Plain(OperationShape.ArrayLiteral, array.Elements),
            FlagsLiteralExpression flags => Plain(OperationShape.FlagsLiteral, flags.Elements),
            FlagReadExpression read => Plain(OperationShape.FlagRead, [read.Receiver, read.Flags]),
            FlagChangeExpression change => Plain(OperationShape.FlagChange, [change.Flags, change.On]),
            SwitchExpression selection => Plain(OperationShape.Switch, [selection.Scrutinee, .. selection.Arms.SelectMany(GuardThenResult)]),
            CoalesceExpression coalesce => Plain(OperationShape.Coalesce, [coalesce.Left, coalesce.Right]),
            UnaryExpression unary => Plain(OperationShape.Unary, [unary.Operand]),
            BinaryExpression binary => Plain(OperationShape.Binary, [binary.Left, binary.Right]),
            CastExpression cast => Plain(OperationShape.Cast, [cast.Operand]),
            AsExpression cast => Plain(OperationShape.As, [cast.Operand]),
            AsyncExpression lift => Plain(OperationShape.AsyncLift, [lift.Operand]),
            CloneExpression clone => Plain(OperationShape.Clone, [clone.Source]),
            ExtensionPropertyAccessExpression access => Stored(OperationShape.ExtensionPropertyAccess, access, [access.Receiver]),
            ArrayCreationExpression creation => Stored(OperationShape.ArrayCreation, creation, [creation.Size]),
            TupleLiteralExpression tuple => Plain(OperationShape.TupleLiteral, tuple.Elements),
            AnonymousObjectExpression anonymous => Plain(OperationShape.AnonymousObject, anonymous.Values),
            SpreadExpression spread => Plain(OperationShape.Spread, [spread.Operand]),
            StackallocExpression allocated => Plain(OperationShape.Stackalloc, [allocated.Size]),
            RangeExpression range => Plain(OperationShape.Range, [.. Present(range.Start), .. Present(range.End)]),
            InterpolatedStringExpression text => Plain(
                OperationShape.InterpolatedString, [.. text.Parts.OfType<InterpolatedStringHole>().Select(hole => hole.Expression)]),
            var leaf => Stored(OperationShape.Leaf, leaf, []),
        };
    }

    private static BoundOperation Plain(OperationShape shape, IReadOnlyList<IFailureValue> operands)
    {
        return new(shape, operands, 0, 0, false);
    }

    private static BoundOperation Declared(OperationShape shape, IReadOnlyList<IFailureValue> operands, bool isFailed)
    {
        return new(shape, operands, 1, isFailed ? 1 : 0, false);
    }

    private static BoundOperation Stored(OperationShape shape, Expression value, IReadOnlyList<IFailureValue> operands)
    {
        return new(shape, operands, 0, 0, AssignmentTargets.HasFailedType(value));
    }

    private static BoundOperation Dispatched(BoundOperation operation, Method? method)
    {
        return operation.Calling(method, (method?.SourceDeclaration ?? method)?.DeclaringType);
    }

    private static IReadOnlyList<Expression> Present(Expression? operand)
    {
        return operand is null ? [] : [operand];
    }

    private static IReadOnlyList<Expression> GuardThenResult(SwitchArm arm)
    {
        return arm.Guard is { } guard ? [guard, arm.Result] : [arm.Result];
    }
}