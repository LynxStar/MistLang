using System.Collections.Immutable;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal enum FailureRole
{
    PriorAndAnalysis,
    PriorOnly,
    AnalysisOnly,
    ThroughResultSlot,
    Independent,
}

internal readonly record struct FailureInput(Expression Value, FailureRole Role = FailureRole.PriorAndAnalysis);

// Reported and pending are independent. An operation can already have a complaint and still need analysis of its inputs.
internal readonly record struct OperationFailure(ImmutableArray<FailureInput> Inputs, bool Reported = false, bool Pending = false)
{
    public static OperationFailure Of(Expression value)
    {
        var operation = Describe(value);
        return PriorFailure.RejectedNewtype(value.Type) ? operation with { Reported = true } : operation;
    }

    private static OperationFailure Describe(Expression value)
    {
        return value switch
        {
            ErrorExpression error => new([.. error.Children.Select(AnalysisInput)],
                Reported: error.IsReported, Pending: !error.IsReported),
            LocalReferenceExpression reference => new(
                reference.Local.FailureSource is { } source ? [AnalysisInput(source)] : [],
                Reported: reference.Local.IsFailed),
            LambdaExpression lambda => new([], Reported: lambda.Parameters.Any(parameter => parameter.TypeIsFailed)),
            InvocationExpression call => new([new(call.Receiver), .. Arguments(call.Arguments, call.EmptySpreads)],
                Reported: PriorFailure.InTypeSlot(call.Type, (call.Signature?.SourceDeclaration ?? call.Signature)?.ReturnTypeIsFailed == true),
                Pending: HasAbstractDispatch(call.Method)),
            MethodGroupExpression group => new(Receiver(group.Receiver),
                Reported: group.Candidates.Count > 0 && group.Candidates.All(LocalFunctionBinder.IsRejected)),
            MethodReferenceExpression reference => new([], Reported: LocalFunctionBinder.IsRejected(reference.Method)),
            FunctionReferenceExpression reference => new(Receiver(reference.Receiver),
                Reported: LocalFunctionBinder.IsRejected(reference.Method), Pending: HasAbstractDispatch(reference.Method)),
            MemberAccessExpression access => new([new(access.Receiver)],
                Reported: access.IsFailed || StorageTypeIsFailed(access),
                Pending: access.Type is ErrorType && (access.IsConditional
                    || (access.Receiver.Type is UnknownType && access.Member is null or NotFoundResult))),
            IndexExpression index => new([new(index.Receiver), .. Arguments(index.Arguments, index.EmptySpreads)], Reported: StorageTypeIsFailed(index)),
            AssignmentExpression assignment => new([new(assignment.Target), new(assignment.Value)]),
            CompoundAssignmentExpression compound => new([new(compound.Target), new(compound.Value)]),
            ReplaceExpression replace => new([new(replace.Slot, FailureRole.PriorOnly), new(replace.Value, FailureRole.Independent)]),
            NewExpression creation => new([.. Arguments(creation.Arguments, creation.EmptySpreads),
                .. creation.Initializer.Select(entry => new FailureInput(entry.Value))],
                Reported: creation.Initializer.Any(entry => entry.IsTargetFailed)),
            ImplicitConversionExpression conversion => new([new(conversion.Operand)]),
            SpreadSourceExpression source => new([new(source.Operand)]),
            SpreadSourceReadExpression read => new([new(read.Source, FailureRole.PriorOnly)]),
            ArrayLiteralExpression array => new([.. array.Elements.Select(ValueInput)]),
            FlagsLiteralExpression flags => new([.. flags.Elements.Select(ValueInput)]),
            FlagReadExpression read => new([new(read.Receiver), new(read.Flags)]),
            FlagChangeExpression change => new([new(change.Flags), new(change.On)]),
            SwitchExpression selection => new([new(selection.Scrutinee), .. selection.Arms.SelectMany(ArmInputs)]),
            CoalesceExpression coalesce => new([new(coalesce.Left, FailureRole.ThroughResultSlot), AnalysisInput(coalesce.Right)]),
            UnaryExpression unary => new([new(unary.Operand)], Pending: unary.Type is ErrorType),
            BinaryExpression binary => new([new(binary.Left), new(binary.Right)], Pending: binary.Type is ErrorType),
            CastExpression cast => new([AnalysisInput(cast.Operand)]),
            AsExpression cast => new([AnalysisInput(cast.Operand)]),
            AsyncExpression lift => new([AnalysisInput(lift.Operand)]),
            CloneExpression clone => new([AnalysisInput(clone.Source)]),
            ExtensionPropertyAccessExpression access => new([AnalysisInput(access.Receiver)], Reported: StorageTypeIsFailed(access)),
            ArrayCreationExpression creation => new([AnalysisInput(creation.Size)], Reported: StorageTypeIsFailed(creation)),
            TupleLiteralExpression tuple => new([.. tuple.Elements.Select(AnalysisInput)]),
            AnonymousObjectExpression anonymous => new([.. anonymous.Values.Select(AnalysisInput)]),
            SpreadExpression spread => new([AnalysisInput(spread.Operand)]),
            StackallocExpression allocated => new([AnalysisInput(allocated.Size)]),
            RangeExpression range => new([.. new[] { range.Start, range.End }.OfType<Expression>().Select(AnalysisInput)]),
            InterpolatedStringExpression text => new([.. text.Parts.OfType<InterpolatedStringHole>().Select(hole => AnalysisInput(hole.Expression))]),
            _ => new([], Reported: StorageTypeIsFailed(value)),
        };
    }

    private static FailureInput ValueInput(Expression input)
    {
        return new(input);
    }

    private static FailureInput AnalysisInput(Expression input)
    {
        return new(input, FailureRole.AnalysisOnly);
    }

    private static ImmutableArray<FailureInput> Receiver(Expression? receiver)
    {
        return receiver is null ? [] : [new(receiver)];
    }

    private static IEnumerable<FailureInput> Arguments(IReadOnlyList<Expression> arguments, IReadOnlyList<EmptySpread> spreads)
    {
        return EmptySpread.InOrder(arguments, spreads).Select(ValueInput);
    }

    private static IEnumerable<FailureInput> ArmInputs(SwitchArm arm)
    {
        if(arm.Guard is { } guard)
        {
            yield return new(guard);
        }

        yield return new(arm.Result);
    }

    private static bool StorageTypeIsFailed(Expression value)
    {
        return PriorFailure.InTypeSlot(value.Type, AssignmentTargets.HasFailedType(value));
    }

    private static bool HasAbstractDispatch(Method? method)
    {
        return method is { Modifiers.IsStatic: false } && (method.SourceDeclaration ?? method).DeclaringType is AbstractType;
    }
}