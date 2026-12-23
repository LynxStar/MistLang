using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    /// <summary>
    /// The struct an optional selection lends where a leaf stores the struct itself. No managed reference to the optional reaches
    /// such a leaf, so the selection is held as a loan. A struct that may be copied is lent by its own resumable carriers.
    /// </summary>
    internal static IMistType? SelectedOptionalPayload(Expression selection)
    {
        var source = LocationOperand(selection);
        return source is SwitchExpression or CoalesceExpression
            && OptionalUnion.InnerType(TypeNameEmitter.Closed(source.Type)) is { } payload && TypeNameEmitter.IsValueKind(payload)
            && LendingConvention.LocatedStruct(payload) && !LendingConvention.AllowsPrivateCopy(payload) && LendsPayload(source, source.Type)
                ? payload
                : null;
    }

    internal static bool ResumesSelectedOptional(Expression source)
    {
        return !blockingAwaits && UnitHoisting.BodyAwaits() && SelectedOptionalPayload(source) is not null && LeavesOutliveSelection(source);
    }

    private static bool LendsPayload(Expression source, IMistType optional)
    {
        var operand = AsyncLoanOperand(source);
        return IsOptionalInjection(operand, optional) || (operand switch
        {
            SwitchExpression choice => PackTuplePatterns.Reached(choice.Arms).Any(arm => LendsPayload(arm.Result, optional)),
            CoalesceExpression choice => LendsPayload(choice.Left, optional) || LendsPayload(choice.Right, optional),
            _ => ForwardedBorrow(operand) is not null,
        });
    }

    private static bool EmitSelectedOptional(Expression source, IMistType payload, bool readOnly, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(UnitHoisting.BorrowOf(source) is { } held)
        {
            writer.Append(held);
            return true;
        }

        if(ContainsAwait(source) || PlanLender(source, stack: true) is not { } plan || !AcceptsOptionalLender(plan, payload))
        {
            return false;
        }

        EmitStackOptionalPayload(plan, payload, readOnly, writer, diagnostics);
        return true;
    }
}