using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    internal static bool IsSuspendingCarrierSelection(Expression source, IMistType target)
    {
        return IsSuspendingOptionalSelection(source, target)
            || (SelectedUnionCarrier(source, target) is not null && MaySelectLender(source));
    }

    private static UnionType? SelectedUnionCarrier(Expression source, IMistType target)
    {
        return HasLenderSelection(source)
            && Requirement.Unrefined(TypeNameEmitter.Closed(target)) is UnionType union && !OptionalUnion.IsOptional(union)
            && BorrowedCarrier.Supports(union)
            ? union : null;
    }

    private static string PrepareCarrierSelection(Expression source, IMistType target, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(SelectedUnionCarrier(source, target) is not { } carrier)
        {
            return PrepareOptionalSelection(source, target, writer, diagnostics);
        }

        using var patterns = LocalNames.EnterPatterns();
        if(PlanLender(source, resumable: true) is not { } plan || !AcceptsStackUnionLoan(plan, carrier))
        {
            RefuseSuspendedSelection(source, diagnostics,
                "Evaluate the selector and later arguments in their original order, then borrow the lender in the selected branch");
            return "default";
        }

        var held = TemporaryName();
        var borrow = new UnionBorrow(carrier, readOnly: false, deferred: true, writer, diagnostics);
        writer.Write($"{borrow.DeferredType} {held} = ");
        borrow.Emit(plan);
        writer.Append(";");
        writer.AppendLine();
        return $"{held}()";
    }

    private sealed class UnionBorrow(UnionType carrier, bool readOnly, bool deferred, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        private readonly string borrow = BorrowedCarrier.Type(carrier, readOnly);
        private readonly string direction = readOnly ? "in" : "ref";

        public string DeferredType => $"{TypeNames.Of("System.Func")}<{borrow}>";

        public void Emit(LenderPlan plan)
        {
            switch(plan)
            {
                case LenderPlan.Selection selection:
                    EmitLocationSelection(selection.Choice, writer, diagnostics, byRef: false, arm => Emit(selection.Arms[arm]));
                    break;
                case LenderPlan.Coalescing coalescing:
                    if(UnionCoalescingPayload(coalescing, carrier) is not null)
                    {
                        EmitPresence(coalescing.Left, coalescing.Choice.Left.Type);
                    }
                    else
                    {
                        EmitTaggedPresence(coalescing);
                    }

                    Emit(coalescing.Right);
                    writer.Append(")");
                    break;
                case LenderPlan.Leaf leaf when leaf.HasLender && OptionalUnionLoanMember(leaf.Operand.Type, carrier) is not null:
                    EmitOptionalMember(leaf, leaf.Operand);
                    break;
                case LenderPlan.FieldProjection field when OptionalUnionLoanMember(field.Access.Type, carrier) is not null:
                    EmitOptionalMember(field, field.Access);
                    break;
                case LenderPlan.FieldProjection field:
                    if(deferred)
                    {
                        EmitDeferredLocation(field.Access.Type, () => EmitProjectedFieldOperand(field, writer, diagnostics, resumable: true));
                    }
                    else
                    {
                        writer.Append($"new {borrow}({direction} ");
                        EmitProjectedFieldLocation(field, readOnly, writer, diagnostics);
                        writer.Append(")");
                    }

                    break;
                case LenderPlan.Leaf leaf:
                    EmitLeaf(leaf);
                    break;
            }
        }

        private void EmitOptionalMember(LenderPlan plan, Expression operand)
        {
            EmitPresence(plan, operand.Type);
            EmitTemporary(new VoidLiteralExpression(operand.Node, VoidReading.Singleton, carrier.Constituents.First(OptionalUnion.IsVoid)));
            writer.Append(")");
        }

        private void EmitTaggedPresence(LenderPlan.Coalescing coalescing)
        {
            var source = TaggedCoalescingSource(coalescing, carrier)!;
            var selected = TemporaryName();
            var test = TaggedOptional.AbsenceTest(source, deferred ? $"{selected}().Value" : $"{selected}.Value");
            writer.Append("((");
            if(SameLocationType(source, carrier))
            {
                Emit(coalescing.Left);
                writer.Append($") is var {selected} && !({test}) ? {selected} : ");
                return;
            }

            if(deferred)
            {
                EmitUnionLoanValue(coalescing.Left, source, TypeNameEmitter.EmitInferable(source), writer, diagnostics, resumable: true);
                writer.Append($") is var {selected} && !({TaggedOptional.AbsenceTest(source, selected)}) ? ");
                EmitDeferredTemporary(() => writer.Append($"{selected}.WithoutVoid()"));
            }
            else
            {
                new UnionBorrow(source, readOnly, deferred: false, writer, diagnostics).Emit(coalescing.Left);
                writer.Append($") is var {selected} && !({test}) ? ");
                _ = EmitWidenedBorrow(source, carrier, selected, readOnly, writer,
                    () => writer.Append($"(new {TypeNameEmitter.EmitInferable(carrier)}[] {{ {selected}.Value.WithoutVoid() }})[0]"));
            }

            writer.Append(" : ");
        }

        private void EmitPresence(LenderPlan optional, IMistType optionalType)
        {
            var selected = TemporaryName();
            writer.Append("((");
            if(deferred)
            {
                EmitOptionalLocation(optional, OptionalUnion.InnerType(TypeNameEmitter.Closed(optionalType))!, writer, diagnostics, resumable: true);
                writer.Append($").WhenPresent() is {{ }} {selected} ? ({DeferredType})(() => new {borrow}(ref {selected}.Member)) : ");
            }
            else
            {
                EmitStackOptionalLocation(optional, optionalType, readOnly, writer, diagnostics);
                writer.Append($") is var {selected} && {selected}.Value is not null ? new {borrow}({direction} {selected}.Member) : ");
            }
        }

        private void EmitLeaf(LenderPlan.Leaf leaf)
        {
            var sameCarrier = SameLocationType(leaf.Operand.Type, carrier);
            if(!deferred && ForwardedBorrow(leaf.Operand) is { } loan)
            {
                if(sameCarrier)
                {
                    writer.Append(loan);
                    return;
                }

                if(EmitWidenedBorrow(leaf.Operand, leaf.Operand.Type, carrier, loan, readOnly, writer, diagnostics))
                {
                    return;
                }
            }

            if(!leaf.HasLender || (!sameCarrier && UnionLoanMember(carrier, leaf.Operand.Type) is null))
            {
                EmitTemporary(leaf.Operand);
                return;
            }

            if(deferred)
            {
                EmitDeferredLocation(leaf.Operand.Type, () => EmitPlannedAsyncLocation(leaf, writer, diagnostics, resumable: true));
            }
            else
            {
                writer.Append($"new {borrow}({direction} ");
                EmitLocation(leaf.Operand, writer, diagnostics, readOnly);
                writer.Append(")");
            }
        }

        private void EmitDeferredLocation(IMistType type, Action emitLocation)
        {
            LifetimeLowering.RequireRuntime();
            var locationType = $"{TypeNames.Of("MistOwnership")}.LoanLocation<{TypeNameEmitter.EmitInferable(type)}>";
            var location = TemporaryName();
            writer.Append($"(({locationType})(");
            emitLocation();
            writer.Append($") switch {{ var {location} => ({DeferredType})(() => new {borrow}(ref {location}())) }})");
        }

        private void EmitTemporary(Expression operand)
        {
            if(deferred)
            {
                EmitDeferredTemporary(() => EmitCoerced(operand, carrier, writer, diagnostics));
            }
            else
            {
                writer.Append($"new {borrow}({direction} ");
                EmitTemporaryLocation(operand, writer, diagnostics, target: carrier);
                writer.Append(")");
            }
        }

        private void EmitDeferredTemporary(Action emitValue)
        {
            var held = TemporaryName();
            writer.Append($"(new {TypeNameEmitter.EmitInferable(carrier)}[] {{ ");
            emitValue();
            writer.Append($" }} switch {{ var {held} => ({DeferredType})(() => new {borrow}(ref {held}[0])) }})");
        }
    }
}