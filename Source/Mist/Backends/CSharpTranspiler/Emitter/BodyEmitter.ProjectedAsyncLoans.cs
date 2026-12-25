using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    internal readonly record struct AsyncLoanProjection(IMistType Payload, bool IsOptional)
    {
        public static AsyncLoanProjection? Of(Method? method, Parameter parameter, IMistType? target = null)
        {
            if(!AsyncLentLocations.TakesCell(method, parameter))
            {
                return null;
            }

            var closed = TypeNameEmitter.Closed(target ?? parameter.Type);
            if((LendingConvention.ByLocation(parameter) || LendingConvention.BorrowsGenericUnion(parameter))
                && OptionalUnion.InnerType(closed) is { } payload && TypeNameEmitter.IsValueKind(payload) && CanRestoreAsyncPayload(payload))
            {
                return new AsyncLoanProjection(payload, IsOptional: true);
            }

            var plain = LendingConvention.BorrowsTypeParameter(parameter) || CanRestoreAsyncPayload(closed);
            return plain && LendingConvention.AllowsPrivateCopy(parameter)
                ? new AsyncLoanProjection(closed, IsOptional: false) : null;
        }

        public string Type()
        {
            if(IsOptional)
            {
                return OptionalLocationType(Payload);
            }

            return AsyncLoanRuntime.PlainType(TypeNameEmitter.EmitInferable(Payload));
        }
    }

    internal static string AsyncReceiverLoanType(IMistType receiver, object member)
    {
        var type = TypeNameEmitter.Emit(receiver);
        return UsesAsyncReceiverLoan(receiver) || AsyncReceiverSignatures.TakesLoan(member) ? AsyncLoanRuntime.PlainType(type) : AsyncLentLocations.CellType(type);
    }

    internal static bool UsesAsyncReceiverLoan(IMistType receiver)
    {
        return CanRestoreAsyncPayload(TypeNameEmitter.Closed(receiver));
    }

    private static string? AsyncOptionalLoanName(LocalVariable local)
    {
        return asyncOptionalAliases?.GetValueOrDefault(local)
            ?? (local.Parameter is { } parameter && carrierScope?.AsyncProjection(parameter) is { IsOptional: true }
                ? LocalNames.Identifier(local) : null);
    }

    private static string? AsyncOptionalLoanRead(LocalReferenceExpression reference)
    {
        return AsyncOptionalLoanName(reference.Local) is { } loan
            ? $"{loan}.{(AsyncOptionalPayload(reference) ? "Member" : "Value")}" : null;
    }

    private static bool AsyncOptionalPayload(LocalReferenceExpression reference)
    {
        return reference.IsNarrowed && BorrowedCarrier.Member(reference.Local.Type, reference.Type) is not null;
    }

    internal static bool EmitProjectedAsyncLoan(Expression argument, AsyncLoanProjection projection, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(!projection.IsOptional && TypeNameEmitter.IsReferenceKind(projection.Payload))
        {
            writer.Append($"{projection.Type()}.Hold(");
            EmitCoerced(argument, projection.Payload, writer, diagnostics);
            writer.Append(")");
            return true;
        }

        if(PlanLender(argument) is not { } plan || !AcceptsOptionalLender(plan, projection.Payload))
        {
            return false;
        }

        if(projection.IsOptional)
        {
            EmitOptionalLocation(plan, projection.Payload, writer, diagnostics);
        }
        else
        {
            EmitPlainAsyncLocation(plan, projection, writer, diagnostics);
        }

        return true;
    }

    private static void EmitPlainAsyncLocation(LenderPlan plan, AsyncLoanProjection projection, CSharpWriter writer, DiagnosticBag diagnostics,
        bool resumable = false)
    {
        switch(plan)
        {
            case LenderPlan.Selection selection when TypeNameEmitter.IsValueKind(projection.Payload):
                EmitOptionalLocation(selection, projection.Payload, writer, diagnostics, resumable);
                writer.Append(".AsPlain()");
                break;
            case LenderPlan.Selection selection:
                EmitLocationSelection(selection.Choice, writer, diagnostics, byRef: false,
                    arm => EmitPlainAsyncLocation(selection.Arms[arm], projection, writer, diagnostics, resumable));
                break;
            case LenderPlan.Leaf { Operand: LocalReferenceExpression { IsNarrowed: false } local }
                when local.Local.Parameter is { } parameter && carrierScope?.AsyncProjection(parameter) is { IsOptional: false }:
                writer.Append(LocalNames.Identifier(local.Local));
                break;
            case LenderPlan.Leaf leaf when !OptionalLeaf(leaf.Operand, projection.Payload):
                var type = projection.Type();
                if(leaf.HasLender)
                {
                    writer.Append($"new {type}(");
                    EmitPlannedAsyncLocation(leaf, writer, diagnostics, resumable);
                }
                else
                {
                    writer.Append($"{type}.Hold(");
                    EmitCoerced(leaf.Operand, projection.Payload, writer, diagnostics);
                }

                writer.Append(")");
                break;
            default:
                EmitOptionalLocation(plan, projection.Payload, writer, diagnostics, resumable);
                writer.Append(".AsPlain()");
                break;
        }
    }
}