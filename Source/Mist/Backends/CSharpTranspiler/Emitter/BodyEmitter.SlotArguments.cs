using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private static void EmitClrArgument(Expression argument, IMistType type, CSharpWriter writer, DiagnosticBag diagnostics, bool lends = false)
    {
        writer.Append($"{ConstructionLowering.Runtime()}.PassToClr(");
        if(lends)
        {
            writer.Append($"{ConstructionLowering.Runtime()}.Read<{TypeNameEmitter.Emit(type)}>(");
            EmitEntering(argument, type, writer, diagnostics);
            writer.Append(", false)");
        }
        else
        {
            EmitConstructionValue(argument, type, writer, diagnostics);
        }

        var payload = ConstructionLowering.PayloadOf(type, "passed");
        writer.Append(payload == "passed" ? ")" : $", static passed => {payload})");
    }

    private static void EmitArrayElement(Expression element, IMistType type, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(ConstructionLowering.PassesAliases(type) && (!ConstructionLowering.WithinQuery || ConstructionLowering.StatesAlias(element)))
        {
            EmitClrArgument(element, type, writer, diagnostics);
            writer.Append(".Value");
        }
        else
        {
            EmitEntering(element, type, writer, diagnostics);
        }
    }

    private static void EmitAliasRead(Expression value, IMistType type, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(value is IndexExpression or LocalReferenceExpression { Local.IsIterationVariable: true } || ConstructionLowering.IsMarkedElement(value))
        {
            writer.Append($"{ConstructionLowering.Runtime()}.ReadFromClr<{TypeNameEmitter.Emit(type)}>(");
            EmitEntering(value, type, writer, diagnostics);
            writer.Append(ConstructionLowering.HoldsPayload(type) ? ", static union => union.Payload)" : ")");
        }
        else if(ConstructionLowering.AliasState(value) is { } state)
        {
            EmitConstructionRead(value, type, state, writer, diagnostics);
        }
        else if(ConstructionLowering.HasValueArm(value.Type))
        {
            var pair = TemporaryName();
            writer.Append("(");
            EmitConstructionSource(value, type, writer, diagnostics);
            writer.Append($" is var {pair} && {pair}.Value.Payload is {TypeNames.Of("System.ValueType")} ? {pair} : {ConstructionLowering.Runtime()}.Read({pair}.Value, false))");
        }
        else
        {
            writer.Append($"{ConstructionLowering.Runtime()}.Read<{TypeNameEmitter.Emit(type)}>(");
            EmitEntering(value, type, writer, diagnostics);
            writer.Append(", false)");
        }
    }
}