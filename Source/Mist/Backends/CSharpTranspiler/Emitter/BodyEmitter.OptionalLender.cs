using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private sealed record OptionalLender(IMistType Payload, LenderPlan Location, bool Stack, bool Unwrap);

    private static OptionalLender? OptionalPatternLender(Expression source, IEnumerable<PatternLocationBinding> bindings, bool stack = false)
    {
        var operand = AsyncLoanOperand(source);
        var choice = HasLenderSelection(source);
        var optional = OptionalUnion.InnerType(TypeNameEmitter.Closed(source.Type));
        var payload = optional ?? TypeNameEmitter.Closed(source.Type);
        if((!choice && !IsOptionalInjection(operand, source.Type)) || !TypeNameEmitter.IsValueKind(payload)
            || (stack && ContainsAwait(source))
            || !(CanRestoreAsyncPayload(payload) || (stack && SelectedOptionalPayload(source) is not null && !UnitHoisting.BodyAwaits())))
        {
            return null;
        }

        var locations = bindings.ToArray();
        if(locations.Length == 0 || locations.Any(binding => binding.Project is not null
            || (!SameLocationType(binding.Local.Type, payload) && !SameLocationType(binding.Local.Type, source.Type))
            || (stack && LocalNames.HeldOverAwait(binding.Local))))
        {
            return null;
        }

        return PlanLender(source, stack) is { } plan && AcceptsOptionalLender(plan, payload)
            && (!stack || optional is not null || NeedsOptionalAdapter(plan))
            ? new OptionalLender(payload, plan, stack, Unwrap: optional is null) : null;
    }

    private static bool AcceptsOptionalLender(LenderPlan plan, IMistType payload)
    {
        return plan switch
        {
            LenderPlan.Selection selection => selection.Arms.Values.All(arm => AcceptsOptionalLender(arm, payload)),
            LenderPlan.Coalescing coalescing => AcceptsOptionalLender(coalescing.Left, payload) && AcceptsOptionalLender(coalescing.Right, payload),
            LenderPlan.FieldProjection field => OptionalLeaf(field.Access, payload) || SameLocationType(field.Access.Type, payload),
            LenderPlan.Leaf leaf => OptionalLeaf(leaf.Operand, payload)
                || SameLocationType(leaf.Operand.Type, payload),
            _ => false,
        };
    }

    private static bool OptionalLeaf(Expression source, IMistType payload)
    {
        return source is VoidLiteralExpression { Reading: VoidReading.Absence }
            || (OptionalUnion.InnerType(TypeNameEmitter.Closed(source.Type)) is { } member && SameLocationType(member, payload));
    }

    private static PatternStorage SelectAsyncOptionalPatternSource(OptionalLender lender, DiagnosticBag diagnostics)
    {
        var selected = TemporaryName();
        var writer = new CSharpWriter();
        if(lender.Stack)
        {
            EmitStackOptionalPayload(lender.Location, lender.Payload, readOnly: false, writer, diagnostics);
        }
        else
        {
            EmitOptionalLocation(lender.Location, lender.Payload, writer, diagnostics);
        }

        var test = $"({writer}) is var {selected}";
        if(lender.Unwrap)
        {
            return new PatternStorage($"{selected}.Member", test, Stable: !lender.Stack);
        }

        return lender.Stack ? new PatternStorage($"{selected}.Value", test, Loan: selected)
            : new PatternStorage($"{selected}.Value", test, Stable: true, AsyncOptionalLoan: selected);
    }

    private static string OptionalLocationType(IMistType payload)
    {
        LifetimeLowering.RequireRuntime();
        AsyncLoanRuntime.Used = true;
        return $"{TypeNames.Of("MistAsyncOptionalLoan")}<{TypeNameEmitter.EmitInferable(payload)}>";
    }

    private static void EmitOptionalLocation(LenderPlan location, IMistType payload, CSharpWriter writer, DiagnosticBag diagnostics,
        bool resumable = false)
    {
        switch(location)
        {
            case LenderPlan.Selection selection:
                EmitLocationSelection(selection.Choice, writer, diagnostics, byRef: false,
                    arm => EmitOptionalLocation(selection.Arms[arm], payload, writer, diagnostics, resumable));
                break;
            case LenderPlan.Coalescing coalescing:
                writer.Append("((");
                EmitOptionalLocation(coalescing.Left, payload, writer, diagnostics, resumable);
                writer.Append(").WhenPresent() ?? ");
                EmitOptionalLocation(coalescing.Right, payload, writer, diagnostics, resumable);
                writer.Append(")");
                break;
            case LenderPlan.FieldProjection field:
                EmitAsyncProjectedField(field, payload, writer, diagnostics, resumable);
                break;
            case LenderPlan.Leaf { Operand: LocalReferenceExpression { IsNarrowed: false } local }
                when AsyncOptionalLoanName(local.Local) is { } loan:
                writer.Append(loan);
                break;
            case LenderPlan.Leaf leaf:
                var type = OptionalLocationType(payload);
                var factory = OptionalLeaf(leaf.Operand, payload) ? "Optional" : "Standalone";
                writer.Append($"{type}.{(leaf.HasLender ? "From" : "Hold")}{factory}(");
                if(leaf.HasLender)
                {
                    EmitPlannedAsyncLocation(leaf, writer, diagnostics, resumable);
                }
                else if(leaf.Operand is VoidLiteralExpression { Reading: VoidReading.Absence })
                {
                    writer.Append("default");
                }
                else
                {
                    EmitExpression(leaf.Operand, writer, diagnostics);
                }

                writer.Append(")");
                break;
        }
    }
    private static void EmitPlannedAsyncLocation(LenderPlan.Leaf leaf, CSharpWriter writer, DiagnosticBag diagnostics, bool resumable = false)
    {
        var root = leaf.Storage?.Element ?? (resumable ? ResumableLocationRoot(leaf.Operand) : null);
        if(root is not null)
        {
            var saved = CaptureLocationRoot(root, readOnly: false, diagnostics);
            var holder = TemporaryName();
            var type = TypeNameEmitter.EmitInferable(leaf.Operand.Type);
            var ownership = TypeNames.Of("MistOwnership");
            writer.Append($"(({saved.Value}) is var {holder} ? ({ownership}.LoanLocation<{type}>)(() => ref {saved.Restore(leaf.Operand, holder, readOnly: false, diagnostics)}) : null!)");
            return;
        }

        if(leaf.Storage is { RequiresSelection: false, Place.Root: LocalVariable }
            && (leaf.PatternBinding || CanReplayAsyncLender(leaf.Storage)) && leaf.Operand is not LocalReferenceExpression)
        {
            writer.Append($"(() => ref {RenderDirectLocation(leaf.Operand, diagnostics, replayStable: true)})");
            return;
        }

        EmitAsyncLocationOperand(leaf.Operand, leaf.Operand.Type, writer, diagnostics);
    }
}