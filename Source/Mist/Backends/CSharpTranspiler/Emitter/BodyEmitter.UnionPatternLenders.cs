using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private sealed record UnionPatternLoan(UnionType Carrier, LenderPlan Plan, bool Stack);

    private static bool IsUnionLenderInjection(IMistType source, IMistType target)
    {
        return Requirement.Unrefined(TypeNameEmitter.Closed(target)) is UnionType union && !OptionalUnion.IsOptional(union)
            && (UnionLoanMember(union, source) is not null || OptionalUnionLoanMember(source, union) is not null
                || SharesUnionPayload(source, union));
    }

    private static UnionPatternLoan? UnionPatternLender(Expression source, PatternLocationBinding[] bindings, bool stack = false)
    {
        var operand = AsyncLoanOperand(source);
        if(Requirement.Unrefined(TypeNameEmitter.Closed(source.Type)) is not UnionType carrier || OptionalUnion.IsOptional(carrier)
            || (!stack && StoredLocations.StoresInline(carrier))
            || (!HasLenderSelection(operand) && ReferenceEquals(operand, source))
            || bindings.Length == 0 || bindings.Any(binding => binding.Project is not null
                || (stack && LocalNames.HeldOverAwait(binding.Local)))
            || (stack && ContainsAwait(source))
            || PlanLender(source, stack) is not { } plan)
        {
            return null;
        }

        return (stack ? AcceptsStackUnionLoan(plan, carrier) : AcceptsUnionLoan(plan, carrier))
            ? new UnionPatternLoan(carrier, plan, stack) : null;
    }

    private static PatternStorage SelectUnionPatternSource(UnionPatternLoan loan, DiagnosticBag diagnostics)
    {
        var writer = new CSharpWriter();
        var selected = TemporaryName();
        if(loan.Stack)
        {
            new UnionBorrow(loan.Carrier, readOnly: false, deferred: false, writer, diagnostics).Emit(loan.Plan);
            return new PatternStorage($"{selected}.Value", $"({writer}) is var {selected}", Loan: selected);
        }

        EmitUnionLoanValue(loan.Plan, loan.Carrier, TypeNameEmitter.EmitInferable(loan.Carrier), writer, diagnostics);
        return new PatternStorage(selected, $"({writer}) is var {selected}", Stable: true);
    }

    private static bool AcceptsStackUnionLoan(LenderPlan plan, UnionType carrier)
    {
        return plan switch
        {
            LenderPlan.Selection selection => selection.Arms.Values.All(arm => AcceptsStackUnionLoan(arm, carrier)),
            LenderPlan.Coalescing coalescing => (UnionCoalescingPayload(coalescing, carrier) is not null
                || (TaggedCoalescingSource(coalescing, carrier) is { } source && AcceptsStackUnionLoan(coalescing.Left, source)))
                && AcceptsStackUnionLoan(coalescing.Right, carrier),
            LenderPlan.FieldProjection field => UnionLoanMember(carrier, field.Access.Type) is not null
                || OptionalUnionLoanMember(field.Access.Type, carrier) is not null,
            LenderPlan.Leaf leaf => !leaf.HasLender || SameLocationType(leaf.Operand.Type, carrier)
                || UnionLoanMember(carrier, leaf.Operand.Type) is not null || OptionalUnionLoanMember(leaf.Operand.Type, carrier) is not null
                || (!StoredLocations.StoresInline(carrier) && SharesUnionPayload(leaf.Operand.Type, carrier)),
            _ => false,
        };
    }
}