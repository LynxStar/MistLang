using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private static AsyncLoan? FindMixedAsyncSelectionLoan(Expression choice, IMistType carrier)
    {
        var hasLender = false;
        var mixed = false;
        IMistType? firstType = null;
        return PlanLender(choice) is { } plan && accepts(plan, requirePresent: false) && mixed && hasLender
            ? new AsyncLoan(choice, "", carrier, TemporaryName()) { SelectedLender = plan }
            : null;

        bool accepts(LenderPlan plan, bool requirePresent)
        {
            switch(plan)
            {
                case LenderPlan.Selection selection:
                    return selection.Arms.Values.All(arm => accepts(arm, requirePresent));
                case LenderPlan.Coalescing coalescing:
                    mixed = true;
                    return OptionalUnion.InnerType(TypeNameEmitter.Closed(coalescing.Choice.Left.Type)) is { } payload
                        && TypeNameEmitter.IsValueKind(payload)
                        && accepts(coalescing.Left, requirePresent: true) && accepts(coalescing.Right, requirePresent);
                case LenderPlan.Leaf leaf:
                    var type = TypeNameEmitter.Closed(leaf.Operand.Type);
                    firstType ??= type;
                    mixed |= leaf.PatternBinding || !SameLocationType(firstType, type);
                    if(!leaf.HasLender)
                    {
                        return true;
                    }

                    hasLender = true;
                    var restoredType = PresentPayloadType(type, requirePresent) ?? type;
                    return RestoredValue("_", carrier, restoredType, "_") is not null;
                default:
                    return false;
            }
        }
    }

    private static bool HasAsyncPatternSource(SwitchExpression choice)
    {
        if(LifetimeLowering.Active.HoldsScrutinee(choice))
        {
            return false;
        }

        var source = LocationOperand(choice.Scrutinee);
        return HasAsyncPatternSource(source, choice.Arms.SelectMany(arm => LocationBindings(arm.Pattern, source, arm, held: false)));
    }

    private static bool HasAsyncPatternSource(Expression source, IEnumerable<PatternLocationBinding> candidates)
    {
        if(source is LocalReferenceExpression local)
        {
            return AsyncOptionalLoanName(local.Local) is not null || LocalNames.StablePatternLocation(local.Local) is not null
                || (LocalNames.HasCell(local.Local) && BorrowedCarrierName(local.Local) is null);
        }

        if(CanSelectAsyncPatternSource(source))
        {
            return true;
        }

        var bindings = candidates.ToArray();
        return OptionalPatternLender(source, bindings) is not null
            || UnionPatternLender(source, bindings) is not null;
    }

    private static bool CanSelectAsyncPatternSource(Expression source)
    {
        var type = TypeNameEmitter.Closed(source.Type);
        return source is SwitchExpression or CoalesceExpression
            && UnitHoisting.Substitution(source) is null && LendingConvention.Located(type)
            && LendingConvention.AllowsPrivateCopy(type) && CanSupplyAsyncLocation(source, type);
    }

    private static IMistType? PresentPayloadType(IMistType type, bool requirePresent)
    {
        return requirePresent && OptionalUnion.InnerType(type) is { } payload && TypeNameEmitter.IsValueKind(payload)
            ? payload
            : null;
    }

    private static void EmitMixedAsyncSelection(AsyncLoan loan, LenderPlan plan, bool requirePresent, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(plan is LenderPlan.Selection selection)
        {
            EmitLocationSelection(selection.Choice, writer, diagnostics, byRef: false,
                arm => EmitMixedAsyncSelection(loan, selection.Arms[arm], requirePresent, writer, diagnostics));
            return;
        }

        if(plan is LenderPlan.Coalescing coalescing)
        {
            writer.Append("(");
            EmitMixedAsyncSelection(loan, coalescing.Left, requirePresent: true, writer, diagnostics);
            writer.Append(" ?? ");
            EmitMixedAsyncSelection(loan, coalescing.Right, requirePresent, writer, diagnostics);
            writer.Append(")");
            return;
        }

        var location = (LenderPlan.Leaf)plan;
        var leaf = location.Operand;
        var carrier = TypeNameEmitter.EmitInferable(loan.Carrier);
        var ownership = TypeNames.Of("MistOwnership");
        var selectedLoan = $"{ownership}.SelectedLoan<{carrier}>";
        var type = TypeNameEmitter.Closed(leaf.Type);
        var payload = PresentPayloadType(type, requirePresent);
        var lends = location.HasLender;
        if(requirePresent && leaf is VoidLiteralExpression { Reading: VoidReading.Absence })
        {
            writer.Append($"({selectedLoan})null!");
            return;
        }

        if(payload is not null)
        {
            var present = TemporaryName();
            var value = present;
            if(lends)
            {
                writer.Append($"((({ownership}.LoanLocation<{TypeNameEmitter.EmitInferable(type)}>)(");
                EmitPlannedAsyncLocation(location, writer, diagnostics);
                writer.Append($") is var {present} && {present}() is not null) ? ");
                value = $"{ownership}.NarrowedPayload(in {present}())";
            }
            else
            {
                writer.Append($"((({TypeNameEmitter.EmitInferable(type)})(");
                EmitCoerced(leaf, type, writer, diagnostics);
                writer.Append($")) is {{ }} {present} ? ");
            }

            var member = new LocalReferenceExpression(leaf.Node, new LocalVariable(present, payload));
            EmitSelectedLoanLeaf(loan, member, payload, selectedLoan, lends, () =>
            {
                if(lends)
                {
                    writer.Append($"(() => ref {value})");
                }
                else
                {
                    EmitAsyncCarrierValue(member, loan.Carrier, value, writer, diagnostics);
                }
            }, writer, diagnostics);
            writer.Append(" : null!)");
            return;
        }

        EmitSelectedLoanLeaf(loan, leaf, type, selectedLoan, lends, () =>
        {
            if(lends)
            {
                EmitPlannedAsyncLocation(location, writer, diagnostics);
            }
            else
            {
                EmitCoerced(leaf, loan.Carrier, writer, diagnostics);
            }
        }, writer, diagnostics);
    }

    private static void EmitSelectedLoanLeaf(AsyncLoan loan, Expression leaf, IMistType type, string selectedLoan, bool lends,
        Action emitSource, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(!lends)
        {
            var carrier = TypeNameEmitter.EmitInferable(loan.Carrier);
            writer.Append($"new {selectedLoan}(new {AsyncLentLocations.CellType(carrier)}(");
            emitSource();
            writer.Append("))");
            return;
        }

        writer.Append($"{selectedLoan}.FromLocation<{TypeNameEmitter.EmitInferable(type)}>(");
        emitSource();
        var value = TemporaryName();
        var source = TemporaryName();
        var cell = TemporaryName();
        writer.Append($", static {value} => ");
        EmitAsyncCarrierValue(leaf, loan.Carrier, value, writer, diagnostics);
        var location = $"{source}()";
        var restored = RestoredValue($"{cell}.Value", loan.Carrier, type, location);
        writer.Append($", static ({source}, {cell}) => {location} = {restored}, {(loan.FillAt is null ? "false" : "true")})");
    }
}