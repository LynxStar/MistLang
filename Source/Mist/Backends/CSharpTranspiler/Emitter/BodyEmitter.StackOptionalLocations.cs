using Mist.Common.Diagnostics;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private static bool EmitAdaptedSelectionLocation(Expression source, CSharpWriter writer, DiagnosticBag diagnostics, bool readOnly)
    {
        var payload = TypeNameEmitter.Closed(source.Type);
        if((source is CoalesceExpression coalesce && ReachedField(coalesce, readOnly) is not null && SameLocationType(coalesce.Right.Type, source.Type))
            || !LendingConvention.LocatedStruct(payload) || TypeNameEmitter.IsReferenceKind(payload) || ContainsAwait(source) || PlanLender(source, stack: true) is not { } lender
            || !AcceptsOptionalLender(lender, payload) || !NeedsOptionalAdapter(lender))
        {
            return false;
        }

        writer.Append("(");
        EmitStackOptionalPayload(lender, payload, readOnly, writer, diagnostics);
        writer.Append(").Member");
        return true;
    }

    private static bool NeedsOptionalAdapter(LenderPlan lender)
    {
        return lender switch
        {
            LenderPlan.FieldProjection => true,
            LenderPlan.Leaf { Operand: LocalReferenceExpression { IsNarrowed: false, Local: var local } }
                when OptionalUnion.IsOptional(TypeNameEmitter.Closed(local.Type))
                    => BorrowedCarrierName(local) is not null || AsyncOptionalLoanName(local) is not null,
            LenderPlan.Coalescing choice => IsOptionalInjection(AsyncLoanOperand(choice.Choice.Left), choice.Choice.Left.Type)
                || NeedsOptionalAdapter(choice.Left) || NeedsOptionalAdapter(choice.Right),
            LenderPlan.Selection choice => choice.Arms.Any(arm => IsOptionalInjection(AsyncLoanOperand(arm.Key.Result), choice.Choice.Type)
                || NeedsOptionalAdapter(arm.Value)),
            _ => false,
        };
    }

    private static void EmitStackOptionalLocation(LenderPlan location, IMistType optional, bool readOnly, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        EmitStackOptionalPayload(location, OptionalUnion.InnerType(TypeNameEmitter.Closed(optional))!, readOnly, writer, diagnostics);
    }

    private static void EmitStackOptionalPayload(LenderPlan location, IMistType payload, bool readOnly, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        switch(location)
        {
            case LenderPlan.Selection selection:
                EmitLocationSelection(selection.Choice, writer, diagnostics, byRef: false,
                    arm => EmitStackOptionalPayload(selection.Arms[arm], payload, readOnly, writer, diagnostics));
                break;
            case LenderPlan.Coalescing coalescing:
                var selected = TemporaryName();
                writer.Append("((");
                EmitStackOptionalPayload(coalescing.Left, payload, readOnly, writer, diagnostics);
                writer.Append($") is var {selected} && {selected}.Value is not null ? {selected} : ");
                EmitStackOptionalPayload(coalescing.Right, payload, readOnly, writer, diagnostics);
                writer.Append(")");
                break;
            case LenderPlan.FieldProjection field:
                EmitStackProjectedField(field, payload, readOnly, writer, diagnostics);
                break;
            case LenderPlan.Leaf leaf:
                EmitStackOptionalLeaf(leaf, payload, readOnly, writer, diagnostics);
                break;
        }
    }

    private static void EmitStackOptionalLeaf(LenderPlan.Leaf leaf, IMistType payload, bool readOnly, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var type = BorrowedCarrier.OptionalType(payload, readOnly);
        var direction = readOnly ? "in" : "ref";
        if(leaf.Operand is LocalReferenceExpression { IsNarrowed: false } local && OptionalLeaf(local, payload))
        {
            if(AsyncOptionalLoanName(local.Local) is { } asynchronous)
            {
                writer.Append(StackOptionalLoan(asynchronous, local.Type, readOnly));
                return;
            }

            if(ForwardedBorrow(local) is { } synchronous)
            {
                writer.Append(synchronous);
                return;
            }
        }

        writer.Append($"new {type}({direction} ");
        if(leaf.HasLender || NeedsHeldLocation(leaf.Operand))
        {
            EmitLocation(leaf.Operand, writer, diagnostics, readOnly);
        }
        else if(leaf.Operand is VoidLiteralExpression { Reading: VoidReading.Absence })
        {
            EmitAbsentPayloadLocation(payload, writer);
        }
        else
        {
            EmitTemporaryLocation(leaf.Operand, writer, diagnostics, target: OptionalLeaf(leaf.Operand, payload) ? leaf.Operand.Type : payload);
        }

        writer.Append(")");
    }

    private static void EmitAbsentPayloadLocation(IMistType payload, CSharpWriter writer)
    {
        writer.Append($"(new {TypeNameEmitter.EmitInferable(payload)}?[] {{ null }})[0]");
    }
}