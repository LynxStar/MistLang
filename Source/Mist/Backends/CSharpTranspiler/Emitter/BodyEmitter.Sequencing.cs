using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private static void EmitImmediateConditionalTask(Expression call, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var name = TemporaryName();
        EmitSequenced(call, $"var {name} = ", writer, diagnostics);
        writer.WriteLine(DropInsertion.EndChain(name, call.Type, blockingAwaits || !awaitsCleanup));
    }

    private static void EmitReturn(ReturnStatement returnStmt, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(returnStmt.Value is { } value && OptionalUnion.IsVoid(value.Type))
        {
            if(value is InvocationExpression)
            {
                EmitSequenced(value, null, writer, diagnostics);
            }
            else
            {
                using var evaluating = AtStatement(value, writer, diagnostics);
                using var hoisted = EmitHoisted(value, writer, diagnostics, discarded: true);
            }

            writer.WriteLine(BareReturn());
        }
        else if(returnStmt is { IsExitCode: true, Value: { } exitCode })
        {
            EmitSequenced(exitCode, "global::System.Environment.ExitCode = ", writer, diagnostics, slot: returnStmt.TargetType);
            writer.WriteLine("return;");
        }
        else if(returnStmt.Value is not null)
        {
            EmitSequenced(returnStmt.Value, returnStmt.IsRef ? "return ref " : "return ", writer, diagnostics,
                slot: returnStmt.TargetType, lendsResult: returnStmt.IsRef);
        }
        else
        {
            writer.WriteLine(BareReturn());
        }
    }

    internal static void EmitSequenced(
        Expression value,
        string? lead,
        CSharpWriter writer,
        DiagnosticBag diagnostics,
        bool branchTaken = false,
        IMistType? slot = null,
        bool lendsResult = false)
    {
        if(lead is null && value is InvocationExpression conditional && NeedsConditionalBranch(conditional))
        {
            EmitConditionalBranch(conditional, writer, diagnostics);
            return;
        }

        using var evaluating = AtStatement(value, writer, diagnostics);
        using var hoisted = EmitHoisted(value, writer, diagnostics, discarded: lead is null, branchTaken);

        if(hoisted.Consumes(value))
        {
            return;
        }

        using var bound = lead is null ? BindAtStatement(value, writer, diagnostics) : null;
        writer.Write(lead ?? StatementLead(value));
        if(!lendsResult || !CapturedReceivers.CarriesReceiverStorage(value.Type, throughReturn: true)
            || !EmitTrackedReceiverLocation(value, writer, diagnostics, readOnly: false))
        {
            EmitEntering(value, slot, writer, diagnostics);
        }

        writer.Append(";");
        writer.AppendLine();
    }

    internal static void EmitSequencedLocation(Expression value, string lead, CSharpWriter writer, DiagnosticBag diagnostics, bool readOnly = false)
    {
        using var hoisted = EmitHoisted(UnitHoisting.Plan(value, location: true, readOnly: readOnly), writer, diagnostics);
        writer.Write(lead);
        EmitLocation(value, writer, diagnostics, readOnly);
        writer.Append(";");
        writer.AppendLine();
    }

    internal static bool NeedsStatements(Expression value, bool discarded)
    {
        return !UnitHoisting.Plan(value, discarded).IsEmpty
            || (discarded && (EvaluatesCaptures(value)
                || (value is InvocationExpression call && (NeedsConditionalBranch(call) || BindsCallOperands(call)))));
    }

    internal static UnitHoisting.Hoisting EmitHoisted(
        Expression? root, CSharpWriter writer, DiagnosticBag diagnostics, bool discarded = false, bool branchTaken = false)
    {
        return EmitHoisted(UnitHoisting.Plan(root, discarded, branchTaken), writer, diagnostics);
    }

    internal static UnitHoisting.Hoisting EmitHoisted(
        UnitHoisting.Hoisting hoisting, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        foreach(var unplaced in hoisting.Unplaced)
        {
            diagnostics.ReportAtNodeTyped(
                BackendDiagnostics.UnhoistedUnitCall, unplaced.Call.Node, null, unplaced.Call.Method is { } called
                    ? DiagnosticSnapshot.Symbol(called, called.Name)
                    : new SymbolValue("<value-call>", "The call"), new EnumValue(unplaced.Reason));
        }

        foreach(var step in hoisting.Steps)
        {
            if(step.Expression is ResultPropagationExpression propagation && step.Kind == UnitHoisting.StepKind.Propagate)
            {
                hoisting.Bind(step, ResultLowering.Emit(propagation, hoisting, writer, diagnostics));
                continue;
            }

            if(step.Kind == UnitHoisting.StepKind.SpillLocation)
            {
                if(step.ResumableLocation is { } root)
                {
                    hoisting.Bind(step, BindResumableLocation(step.Expression, root, step.ReadOnly, writer, diagnostics));
                    continue;
                }

                var location = TemporaryName();
                writer.Write($"scoped {RefKeywords.For(true, step.ReadOnly)}{TypeNameEmitter.EmitInferable(step.Expression.Type)} {location} = ref ");
                EmitLocation(step.Expression, writer, diagnostics, step.ReadOnly);
                writer.Append(";");
                writer.AppendLine();
                hoisting.Bind(step, location);
                continue;
            }

            if(step.Kind is UnitHoisting.StepKind.Lower or UnitHoisting.StepKind.LowerLocation)
            {
                if(ConditionalLowering.Emit(step.Expression, step.Valued, writer, diagnostics,
                    location: step.Kind == UnitHoisting.StepKind.LowerLocation, readOnly: step.ReadOnly) is { } result)
                {
                    hoisting.Bind(step, result);
                }

                continue;
            }

            if(step.Kind is UnitHoisting.StepKind.Hoist)
            {
                using var evaluating = AtStatement(step.Expression, writer, diagnostics);

                if(step.Expression is InvocationExpression conditional && NeedsConditionalBranch(conditional))
                {
                    EmitConditionalBranch(conditional, writer, diagnostics);
                }
                else if(!EmitStaticUnitCall(step.Expression, writer, diagnostics))
                {
                    using var bound = BindAtStatement(step.Expression, writer, diagnostics);
                    writer.WriteLine($"{Render(step.Expression, diagnostics)};");
                }

                hoisting.Bind(step, "global::Standard.Void.Instance");
                continue;
            }

            var temporary = TemporaryName();
            if(step.Argument is { } argument)
            {
                var type = argument is { Parameter: { } parameter, Type: IFunctionType function } && UnitResultSlots.Yields(parameter.Type, function)
                    ? UnitResultSlots.Function(function)
                    : TypeNameEmitter.EmitInferable(argument.Type);
                writer.Write($"{type} {temporary} = ");
                EmitArgument(step.Expression, argument.Parameter, argument.Type, writer, diagnostics, argument.Method);
                writer.Append(";");
                writer.AppendLine();
            }
            else
            {
                var type = step.InferType ? "var" : TypeNameEmitter.EmitInferable(step.Expression.Type);
                writer.WriteLine($"{type} {temporary} = {Render(step.Expression, diagnostics)};");
            }

            hoisting.Bind(step, temporary);
        }

        return hoisting;
    }
}