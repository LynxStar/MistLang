using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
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
            using(var hoisted = EmitHoisted(value, writer, diagnostics, discarded: true))
            {
                if(value is InvocationExpression && !hoisted.Consumes(value))
                {
                    writer.Write("");
                    EmitExpression(value, writer, diagnostics);
                    writer.Append(";");
                    writer.AppendLine();
                }
            }

            writer.WriteLine(BareReturn());
        }
        else if(returnStmt is { IsExitCode: true, Value: { } exitCode })
        {
            EmitSequenced(exitCode, $"{TypeNames.Of("System.Environment")}.ExitCode = ", writer, diagnostics, slot: returnStmt.TargetType);
            writer.WriteLine("return;");
        }
        else if(returnStmt.Value is not null)
        {
            EmitSequenced(returnStmt.Value, returnStmt.IsRef ? "return ref " : "return ", writer, diagnostics, slot: returnStmt.TargetType);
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
        IMistType? slot = null)
    {
        using var hoisted = EmitHoisted(value, writer, diagnostics, discarded: lead is null, branchTaken);

        if(hoisted.Consumes(value))
        {
            return;
        }

        EmitStatementCall(value, () =>
        {
            writer.Write(lead ?? StatementLead(value));
            EmitEntering(value, slot, writer, diagnostics);
            writer.Append(";");
            writer.AppendLine();
        }, writer);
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
        return !UnitHoisting.Plan(value, discarded).IsEmpty;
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
                hoisting.Bind(step.Expression, ResultLowering.Emit(propagation, hoisting, writer, diagnostics));
                continue;
            }

            if(step.Kind == UnitHoisting.StepKind.Defer)
            {
                var name = TemporaryName();
                var type = TypeNameEmitter.Emit(step.Expression.Type);
                var signature = blockingAwaits ? type : $"async {TypeNames.Of("System.Threading.Tasks.Task")}<{type}>";
                writer.WriteLine($"{signature} {name}()");
                using(writer.Block())
                {
                    EmitSequenced(step.Expression, "return ", writer, diagnostics);
                }

                hoisting.Bind(step.Expression, blockingAwaits ? $"{name}()" : $"(await {name}())");
                continue;
            }

            if(step.Kind == UnitHoisting.StepKind.PrepareLocation)
            {
                hoisting.Bind(step.Expression, PrepareLocation(step.Expression, writer, diagnostics), isLocation: true);
                continue;
            }

            if(step.Kind == UnitHoisting.StepKind.SpillLocation)
            {
                var location = TemporaryName();
                writer.Write($"scoped {RefKeywords.For(true, step.ReadOnly)}{TypeNameEmitter.EmitInferable(step.Expression.Type)} {location} = ref ");
                EmitLocation(step.Expression, writer, diagnostics, step.ReadOnly);
                writer.Append(";");
                writer.AppendLine();
                hoisting.Bind(step.Expression, location, isLocation: true);
                continue;
            }

            if(step.Kind is UnitHoisting.StepKind.Lower or UnitHoisting.StepKind.LowerLocation)
            {
                var location = step.Kind == UnitHoisting.StepKind.LowerLocation;
                if(ConditionalLowering.Emit(step.Expression, step.Valued, writer, diagnostics, location, step.ReadOnly) is { } result)
                {
                    hoisting.Bind(step.Expression, result, isLocation: location);
                }

                continue;
            }

            if(step.Kind is UnitHoisting.StepKind.Hoist)
            {
                if(step.Expression is InvocationExpression { Receiver: MemberAccessExpression { IsConditional: true } } conditional
                    && CompletesPromoted(conditional))
                {
                    ConditionalAsyncCalls.Emit(conditional, blockingAwaits, statement: true, writer, diagnostics, EmitDirect);
                }
                else
                {
                    writer.WriteLine($"{Render(step.Expression, diagnostics)};");
                }

                hoisting.Bind(step.Expression, $"{TypeNames.Of("Standard.Void")}.Instance");
                continue;
            }

            var temporary = TemporaryName();
            var text = CloneDemand.PrivateCopy(step.Expression) is { } copy
                ? RenderPrivateCopy(step.Expression, copy, diagnostics)
                : Render(step.Expression, diagnostics);
            writer.WriteLine($"{TypeNameEmitter.EmitInferable(step.Expression.Type)} {temporary} = {text};");
            hoisting.Bind(step.Expression, temporary, isLocation: true);
        }

        return hoisting;
    }

    private static string PrepareLocation(Expression argument, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        using var patterns = LocalNames.EnterPatterns();
        var source = LocationOperand(argument);
        if(LifetimeLowering.LentAt(source) is { } held)
        {
            EmitSequenced(source, "_ = ", writer, diagnostics);
            return held.Temp;
        }

        var name = TemporaryName();
        var lead = $"{TypeNameEmitter.EmitInferable(source.Type)} {name} = ";
        if(CloneDemand.PrivateCopy(source) is { } copy)
        {
            using var nested = EmitHoisted(source, writer, diagnostics);
            writer.WriteLine($"{lead}{RenderPrivateCopy(source, copy, diagnostics)};");
        }
        else
        {
            EmitSequenced(source, lead, writer, diagnostics);
        }

        return name;
    }
}