using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private static void EmitLocalReceiver(Method? callee, bool more, CSharpWriter writer)
    {
        if(StructReceivers.LocalPassing(callee, EnclosingType) is { } pass)
        {
            writer.Append($"{pass} {ReceiverSpelling.This}{(more ? ", " : "")}");
        }
    }

    private static bool EmitLentReceiver(Expression receiver, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        return OwnedTypes.IsValue(Requirement.Unrefined(receiver.Type)) && EmitHeldLocation(receiver, writer, diagnostics);
    }

    internal static void EmitLocation(Expression argument, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(UnitHoisting.Substitution(argument) is { } substituted)
        {
            writer.Append(argument is ResultPropagationExpression ? RenderTemporaryLocation(argument, substituted, diagnostics) : substituted);
            return;
        }

        if(argument is CloneExpression clone && CloneDemand.IsSkipped(clone))
        {
            EmitLocation(clone.Source, writer, diagnostics);
            return;
        }

        if(argument is SwitchExpression selection)
        {
            EmitSwitchLocation(selection, writer, diagnostics);
            return;
        }

        if(argument is CoalesceExpression coalesce)
        {
            EmitCoalescedLocation(coalesce, writer, diagnostics);
            return;
        }

        if(argument is AssignmentExpression assignment && StorageLocations.NotALocation(assignment.Target) is null
            && !assignment.IsCoalescing)
        {
            EmitAssignedLocation(assignment, writer, diagnostics);
            return;
        }

        if(argument is CompoundAssignmentExpression compound && StorageLocations.NotALocation(compound.Target) is null)
        {
            EmitCompoundLocation(compound, writer, diagnostics);
            return;
        }

        if(Located(argument) is { } location)
        {
            EmitExpression(location, writer, diagnostics);
            return;
        }

        EmitTemporaryLocation(argument, writer, diagnostics);
    }

    private static Expression? Located(Expression argument)
    {
        var inner = Operands.Unwrapped(argument);
        return StorageLocations.NotALocation(inner) is null
            && TypeNameEmitter.EmitInferable(inner.Type) == TypeNameEmitter.EmitInferable(argument.Type)
            ? inner
            : null;
    }

    internal static string RenderTemporaryLocation(Expression value, string rendered, DiagnosticBag diagnostics)
    {
        var writer = new CSharpWriter();
        EmitTemporaryLocation(value, writer, diagnostics, rendered);
        return writer.ToString();
    }

    private static void EmitTemporaryLocation(Expression value, CSharpWriter writer, DiagnosticBag diagnostics, string? rendered = null)
    {
        if(EmitHeldLocation(value, writer, diagnostics, rendered))
        {
            return;
        }

        LifetimeLowering.RequireRuntime();
        writer.Append($"MistOwnership.Lent(ref (new {TypeNameEmitter.EmitInferable(value.Type)}[1])[0], ");
        EmitLentValue(value, writer, diagnostics, rendered);
        writer.Append(")");
    }

    private static void EmitAssignedLocation(AssignmentExpression assignment, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        LifetimeLowering.RequireRuntime();
        writer.Append("MistOwnership.Lent(ref ");
        writer.Append(RenderLocation(assignment.Target, diagnostics));
        writer.Append(", ");
        EmitEntering(assignment.Value, assignment.Target.Type, writer, diagnostics);

        if(LifetimeLowering.MarksAfter(assignment) is [{ Flag: var flag, Owned: true }])
        {
            writer.Append($", ref {flag}");
        }

        writer.Append(")");
    }

    private static void EmitCompoundLocation(CompoundAssignmentExpression compound, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        LifetimeLowering.RequireRuntime();
        var type = TypeNameEmitter.EmitInferable(compound.Type);
        var slot = RenderLocation(compound.Target, diagnostics);
        writer.Append("(");
        if(compound.Target is not LocalReferenceExpression)
        {
            var carrier = IndexerLocations.Carrier(type);
            var bound = TemporaryName();
            writer.Append($"new {carrier}(ref {slot}) is var {bound} && ");
            slot = $"{carrier}.Reference({bound})";
        }

        var marks = LifetimeLowering.MarksAfter(compound);
        writer.Append("(");
        LifetimeLowering.Open(marks, writer);
        writer.Append(CarriedOperator.Applies(compound)
            ? $"{slot} = {Operation(compound, slot, diagnostics)}"
            : OperatorUpdate(compound, slot, diagnostics, updatedLocation: true));
        LifetimeLowering.Close(marks, writer);
        writer.Append($") is var _ ? ref {slot} : ref MistOwnership.NoMatchingLocation<{type}>())");
    }

    private static bool EmitHeldLocation(Expression value, CSharpWriter writer, DiagnosticBag diagnostics, string? rendered = null)
    {
        if(LifetimeLowering.LentAt(value) is not var (temp, flag))
        {
            return false;
        }

        LifetimeLowering.RequireRuntime();
        writer.Append($"MistOwnership.Lent(ref {temp}, ");
        EmitLentValue(value, writer, diagnostics, rendered);
        writer.Append($", ref {flag})");
        return true;
    }

    private static void EmitLentValue(Expression value, CSharpWriter writer, DiagnosticBag diagnostics, string? rendered)
    {
        if(rendered is null)
        {
            EmitMarked(value, writer, diagnostics);
        }
        else
        {
            writer.Append(rendered);
        }
    }

    private static bool EmitLentCopy(Expression argument, Parameter? parameter, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(parameter is null || !LendingConvention.LendsCopy(parameter, argument.Type) || LentCopies.Fresh(argument, FlowGraphs.Shared.Clones))
        {
            return false;
        }

        LifetimeLowering.RequireRuntime();
        writer.Append("MistOwnership.LendCopy(");
        EmitExpression(argument, writer, diagnostics);
        writer.Append(")");
        return true;
    }

    private static string LentOperand(CastOperator? conversion, Expression operand, DiagnosticBag diagnostics)
    {
        if(conversion is null || CloneDemand.Clones is not { } clones || !LentCopies.ClonesOperand(conversion.SourceParameter, operand, clones))
        {
            return Render(operand, diagnostics);
        }

        var counter = 0;
        return StructCopyEmitter.Copy(RenderAt(operand, PostfixPrecedence, diagnostics), OwnedStructCopies.Of(operand.Type, clones), clones, ref counter);
    }
}