using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private static void EmitClrArgument(Expression argument, IMistType type, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        writer.Append($"{ConstructionLowering.Runtime()}.PassToClr(");
        EmitConstructionValue(argument, type, writer, diagnostics);
        writer.Append(ConstructionLowering.HoldsPayload(type) ? ", static union => union.Payload)" : ")");
    }

    private static void EmitAliasRead(Expression value, IMistType type, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(ConstructionLowering.HasValueArm(value.Type))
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