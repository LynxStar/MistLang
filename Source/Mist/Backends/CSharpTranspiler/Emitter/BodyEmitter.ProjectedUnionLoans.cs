using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private sealed record UnionLoan(UnionType Carrier, LenderPlan Plan);

    private static UnionLoan? ProjectedUnionLoan(Expression source, IMistType target, Parameter parameter)
    {
        return (LendingConvention.ByLocation(parameter) || LendingConvention.BorrowsGenericUnion(parameter))
            && Requirement.Unrefined(TypeNameEmitter.Closed(target)) is UnionType carrier && !OptionalUnion.IsOptional(carrier)
            && !StoredLocations.StoresInline(carrier) && carrier.Constituents.Any(StoredLocations.InCarrier)
            && !CanSupplyAsyncCell(AsyncLoanOperand(source), target)
            && PlanLender(source) is { } plan && AcceptsUnionLoan(plan, carrier)
            ? new UnionLoan(carrier, plan) : null;
    }

    private static bool AcceptsUnionLoan(LenderPlan plan, UnionType carrier)
    {
        return plan switch
        {
            LenderPlan.Selection selection => selection.Arms.Values.All(arm => AcceptsUnionLoan(arm, carrier)),
            LenderPlan.Coalescing coalescing => (UnionCoalescingPayload(coalescing, carrier) is not null
                || (TaggedCoalescingSource(coalescing, carrier) is { } source && AcceptsUnionLoan(coalescing.Left, source)))
                && AcceptsUnionLoan(coalescing.Right, carrier),
            LenderPlan.FieldProjection field => UnionLoanMember(carrier, field.Access.Type) is not null
                || OptionalUnionLoanMember(field.Access.Type, carrier) is not null,
            LenderPlan.Leaf leaf => !leaf.HasLender || SharesUnionPayload(leaf.Operand.Type, carrier)
                || UnionLoanMember(carrier, leaf.Operand.Type) is not null || OptionalUnionLoanMember(leaf.Operand.Type, carrier) is not null,
            _ => false,
        };
    }

    private static IMistType? UnionCoalescingPayload(LenderPlan.Coalescing coalescing, UnionType carrier)
    {
        return OptionalUnion.InnerType(TypeNameEmitter.Closed(coalescing.Choice.Left.Type)) is { } payload
            && AcceptsOptionalLender(coalescing.Left, payload) && UnionLoanMember(carrier, payload) is not null
            ? payload : null;
    }

    private static UnionType? TaggedCoalescingSource(LenderPlan.Coalescing coalescing, UnionType carrier)
    {
        if(TaggedOptional.VoidArm(carrier) is not null)
        {
            return carrier;
        }

        return Requirement.Unrefined(TypeNameEmitter.Closed(coalescing.Choice.Left.Type)) is UnionType wide
            && TaggedOptional.VoidArm(wide) is not null && !StoredLocations.StoresInline(wide) && !StoredLocations.StoresInline(carrier)
            && wide.Constituents.Count == carrier.Constituents.Count + 1
            && carrier.Constituents.All(member => wide.Constituents.Any(candidate => SameLocationType(member, candidate)))
            ? wide : null;
    }

    private static UnionStorage.Entry? UnionLoanMember(UnionType carrier, IMistType payload)
    {
        var entries = UnionStorage.Members(carrier).Where(entry =>
            StoredLocations.InCarrier(entry.Member) && SameLocationType(entry.Member, payload)).ToArray();
        return entries is [var member] ? member : null;
    }

    private static UnionStorage.Entry? OptionalUnionLoanMember(IMistType type, UnionType carrier)
    {
        return OptionalUnion.ContainsVoid(carrier) && OptionalUnion.InnerType(TypeNameEmitter.Closed(type)) is { } payload
            ? UnionLoanMember(carrier, payload) : null;
    }

    private static bool SharesUnionPayload(IMistType type, UnionType carrier)
    {
        return Requirement.Unrefined(TypeNameEmitter.Closed(type)) is UnionType source
            && !OptionalUnion.IsOptional(source) && !StoredLocations.StoresInline(source)
            && source.Constituents.All(member => carrier.Constituents.Any(target => SameLocationType(member, target)));
    }

    internal static bool EmitProjectedUnionLoan(Expression source, IMistType target, Parameter parameter, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(ProjectedUnionLoan(source, target, parameter) is not { } loan)
        {
            return false;
        }

        var type = TypeNameEmitter.EmitInferable(target);
        var cell = AsyncLentLocations.CellType(type);
        writer.Append($"new {cell}(");
        EmitUnionLoanValue(loan.Plan, loan.Carrier, type, writer, diagnostics);
        writer.Append(")");
        return true;
    }

    private static void EmitUnionLoanValue(LenderPlan plan, UnionType carrier, string type, CSharpWriter writer, DiagnosticBag diagnostics,
        bool resumable = false)
    {
        switch(plan)
        {
            case LenderPlan.Selection selection:
                EmitLocationSelection(selection.Choice, writer, diagnostics, byRef: false,
                    arm => EmitUnionLoanValue(selection.Arms[arm], carrier, type, writer, diagnostics, resumable));
                break;
            case LenderPlan.Coalescing coalescing:
                var selected = TemporaryName();
                writer.Append("((");
                if(UnionCoalescingPayload(coalescing, carrier) is { } payload)
                {
                    EmitOptionalLocation(coalescing.Left, payload, writer, diagnostics, resumable);
                    writer.Append($").WhenPresent() is {{ }} {selected} ? ");
                    EmitUnionLoanMember(type, UnionLoanMember(carrier, payload)!, () => writer.Append($"() => ref {selected}.Member"), writer);
                    writer.Append(" : ");
                }
                else
                {
                    var source = TaggedCoalescingSource(coalescing, carrier)!;
                    EmitUnionLoanValue(coalescing.Left, source, TypeNameEmitter.EmitInferable(source), writer, diagnostics, resumable);
                    var presentValue = SameLocationType(source, carrier) ? selected : $"{selected}.WithoutVoid()";
                    writer.Append($") is var {selected} && !({TaggedOptional.AbsenceTest(source, selected)}) ? {presentValue} : ");
                }

                EmitUnionLoanValue(coalescing.Right, carrier, type, writer, diagnostics, resumable);
                writer.Append(")");
                break;
            case LenderPlan.Leaf leaf when leaf.HasLender && OptionalUnionLoanMember(leaf.Operand.Type, carrier) is { } optional:
                EmitOptionalUnionMember(leaf, leaf.Operand, carrier, type, optional, writer, diagnostics, resumable);
                break;
            case LenderPlan.FieldProjection field when OptionalUnionLoanMember(field.Access.Type, carrier) is { } optionalField:
                EmitOptionalUnionMember(field, field.Access, carrier, type, optionalField, writer, diagnostics, resumable);
                break;
            case LenderPlan.FieldProjection field:
                EmitUnionLoanMember(type, UnionLoanMember(carrier, field.Access.Type)!,
                    () => EmitProjectedFieldOperand(field, writer, diagnostics, resumable), writer);
                break;
            case LenderPlan.Leaf leaf when leaf.HasLender && UnionLoanMember(carrier, leaf.Operand.Type) is { } member:
                EmitUnionLoanMember(type, member, () => EmitPlannedAsyncLocation(leaf, writer, diagnostics, resumable), writer);
                break;
            case LenderPlan.Leaf leaf:
                EmitCoerced(leaf.Operand, carrier, writer, diagnostics);
                break;
        }
    }

    private static void EmitOptionalUnionMember(LenderPlan plan, Expression operand, UnionType carrier, string type,
        UnionStorage.Entry optional, CSharpWriter writer, DiagnosticBag diagnostics, bool resumable)
    {
        var present = TemporaryName();
        writer.Append("((");
        EmitOptionalLocation(plan, optional.Member, writer, diagnostics, resumable);
        writer.Append($").WhenPresent() is {{ }} {present} ? ");
        EmitUnionLoanMember(type, optional, () => writer.Append($"() => ref {present}.Member"), writer);
        writer.Append(" : ");
        EmitCoerced(new VoidLiteralExpression(operand.Node, VoidReading.Singleton, carrier.Constituents.First(OptionalUnion.IsVoid)), carrier, writer, diagnostics);
        writer.Append(")");
    }

    private static void EmitUnionLoanMember(string type, UnionStorage.Entry member, Action emitLocation, CSharpWriter writer)
    {
        LifetimeLowering.RequireRuntime();
        var ownership = TypeNames.Of("MistOwnership");
        var payload = TypeNameEmitter.EmitInferable(member.Member);
        writer.Append($"{type}.{UnionCarrierNames.SharedEntry}({member.Tag}, ({ownership}.LoanLocation<{payload}>)(");
        emitLocation();
        writer.Append("))");
    }
}