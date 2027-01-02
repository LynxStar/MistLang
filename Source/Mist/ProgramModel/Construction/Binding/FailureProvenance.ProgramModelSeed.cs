using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.ProgramModel.Construction.Binding;

internal enum FailureRole : byte
{
    PriorAndAnalysis,
    PriorOnly,
    AnalysisOnly,
    ThroughResultSlot,
    Independent,
}

internal readonly struct OperationFailure(OperationShape shape, IReadOnlyList<IFailureValue> operands, bool reported, bool pending)
{
    public IReadOnlyList<IFailureValue> Operands { get; } = operands;

    public bool Reported { get; } = reported;

    public bool Pending { get; } = pending;

    public FailureRole RoleAt(int position)
    {
        return shape switch
        {
            OperationShape.Coalesce when position == 0 => FailureRole.ThroughResultSlot,
            OperationShape.Replace when position > 0 => FailureRole.Independent,
            OperationShape.Replace or OperationShape.SpreadSourceRead => FailureRole.PriorOnly,
            OperationShape.Coalesce or OperationShape.RetainedError or OperationShape.LocalRead or OperationShape.Cast
                or OperationShape.As or OperationShape.AsyncLift or OperationShape.Clone or OperationShape.ExtensionPropertyAccess
                or OperationShape.ArrayCreation or OperationShape.TupleLiteral or OperationShape.AnonymousObject or OperationShape.Spread
                or OperationShape.Stackalloc or OperationShape.Range or OperationShape.InterpolatedString => FailureRole.AnalysisOnly,
            _ => FailureRole.PriorAndAnalysis,
        };
    }
}

internal sealed class FailureProvenance(IFailureView view, IMistType errorType, IMistType unknownType)
{
    public OperationFailure Describe(IFailureValue value)
    {
        var operation = view.Read(value);
        var resultType = value.Type;
        return new OperationFailure(
            operation.Shape, operation.Operands, IsReportedItself(operation, resultType), IsPendingItself(operation, resultType));
    }

    public bool IsReported(IFailureValue value)
    {
        var operation = Describe(value);
        if(operation.Reported)
        {
            return true;
        }

        for(var index = 0; index < operation.Operands.Count; index++)
        {
            var failed = operation.RoleAt(index) switch
            {
                FailureRole.PriorAndAnalysis or FailureRole.PriorOnly => IsReported(operation.Operands[index]),
                FailureRole.ThroughResultSlot => InTypeSlot(value.Type, operation.Operands[index]),
                _ => false,
            };

            if(failed)
            {
                return true;
            }
        }

        return false;
    }

    public bool NeedsAnalysis(IFailureValue value)
    {
        var operation = Describe(value);
        if(operation.Pending)
        {
            return true;
        }

        for(var index = 0; index < operation.Operands.Count; index++)
        {
            if(IsAnalyzed(operation.RoleAt(index)) && NeedsAnalysis(operation.Operands[index]))
            {
                return true;
            }
        }

        return false;
    }

    public IReadOnlyList<IFailureValue> AnalysisInputs(IFailureValue value)
    {
        var operation = Describe(value);
        var inputs = new List<IFailureValue>();
        for(var index = 0; index < operation.Operands.Count; index++)
        {
            if(IsAnalyzed(operation.RoleAt(index)))
            {
                inputs.Add(operation.Operands[index]);
            }
        }

        return inputs;
    }

    public bool InTypeSlot(IMistType? slot, bool enclosingTypeFailed)
    {
        return enclosingTypeFailed && HoldsError(slot);
    }

    public bool InTypeSlot(IMistType? slot, IFailureValue source)
    {
        return HoldsError(slot) && IsReported(source);
    }

    public bool IsRejectedNewtype(IMistType candidate)
    {
        return view.IsSourceRejected(candidate) || (candidate is IConstructedType constructed && view.IsSourceRejected(constructed.Definition));
    }

    private static bool IsAnalyzed(FailureRole role)
    {
        return role is FailureRole.PriorAndAnalysis or FailureRole.AnalysisOnly or FailureRole.ThroughResultSlot;
    }

    private bool IsReportedItself(BoundOperation operation, IMistType resultType)
    {
        var failed = operation.FailedDeclarations > 0
            && (operation.Shape != OperationShape.MethodGroup || operation.FailedDeclarations == operation.Declarations);
        return failed || InTypeSlot(resultType, operation.IsTypeFailed) || IsRejectedNewtype(resultType);
    }

    private bool IsPendingItself(BoundOperation operation, IMistType resultType)
    {
        return operation.Shape switch
        {
            OperationShape.RetainedError => operation.FailedDeclarations == 0,
            OperationShape.Unary or OperationShape.Binary => ReferenceEquals(resultType, errorType),
            OperationShape.MemberAccess => ReferenceEquals(resultType, errorType) && (operation.IsConditional || FoundNothingOnUnknown(operation)),
            _ => operation is { Called.Modifiers.IsStatic: false, CalledOn: IAbstractType },
        };
    }

    private bool FoundNothingOnUnknown(BoundOperation access)
    {
        return ReferenceEquals(access.Operands[0].Type, unknownType) && access.Member is null or NotFoundResult;
    }

    private bool HoldsError(IMistType? slot)
    {
        return slot switch
        {
            ITupleType tuple => AnyHoldsError(tuple.ElementTypes),
            IUnionType union => AnyHoldsError(union.Constituents),
            IFunctionType function => HoldsError(function.ReturnType) || AnyHoldsError(function.ParameterTypes),
            IConstructedType constructed => AnyHoldsError(constructed.TypeArguments),
            _ => ReferenceEquals(slot, errorType),
        };
    }

    private bool AnyHoldsError(IReadOnlyList<IMistType> slots)
    {
        for(var index = 0; index < slots.Count; index++)
        {
            if(HoldsError(slots[index]))
            {
                return true;
            }
        }

        return false;
    }
}