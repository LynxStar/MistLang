using Mist.Common.Diagnostics;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static class ResultLowering
{
    public static void EmitConstruction(ResultConstructionExpression construction, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        writer.Append($"{TypeNameEmitter.Emit(construction.Type)}.{(construction.Case == ResultCase.Success ? "Success" : "Failure")}(");
        var result = ResultTypes.Of(construction.Type)!;
        var payloadType = construction.Case == ResultCase.Success ? result.Success : result.Error;
        if(OptionalUnion.IsVoid(construction.Payload.Type) && OptionalUnion.ContainsVoid(payloadType))
        {
            writer.Append("null");
        }
        else
        {
            BodyEmitter.EmitEntering(construction.Payload, payloadType, writer, diagnostics);
        }

        writer.Append(")");
    }

    public static (string Text, bool IsLocation) Emit(ResultPropagationExpression propagation, UnitHoisting.Hoisting hoisting, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var snapshot = BodyEmitter.TemporaryName();
        var result = ResultTypes.Of(TypeNameEmitter.Closed(propagation.Result.Type))!;
        writer.WriteLine($"var {snapshot} = {BodyEmitter.Render(propagation.Operand, diagnostics)};");
        writer.WriteLine($"if (!{snapshot}.IsSuccess)");
        using(writer.Block())
        {
            hoisting.Bind(propagation.ErrorValue, ResultPayloads.Read(snapshot, result, ResultCase.Failure));
            BodyEmitter.EmitStatement(propagation.FailureReturn, writer, diagnostics);
        }

        return ResultPayloads.Stored(snapshot, result) is { } location
            ? (location, true)
            : (ResultPayloads.Read(snapshot, result, ResultCase.Success), false);
    }
}