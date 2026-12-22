using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private static bool TryEmitEndingValue(Expression expression, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(!LifetimeLowering.Active.EndsAtStatement(expression))
        {
            return false;
        }

        using var emission = EmissionDiagnostics.Enter(diagnostics, expression.Node);
        var ended = TemporaryName();
        if(ConstructionLowering.Tracks(TypeNameEmitter.Closed(expression.Type)))
        {
            writer.Append($"{ConstructionLowering.Runtime()}.Release(");
            EmitConstructionValue(expression, expression.Type, writer, diagnostics);
            var state = ConstructionLowering.CarriesFieldState(expression.Type) ? TemporaryName() : "_";
            writer.Append($", static ({ended}, {state}) => {{ {DropInsertion.EndChain(ended, expression.Type, blocking: true, state)} }})");
            return true;
        }

        LifetimeLowering.RequireRuntime();
        if(AwaitsEndingValue(expression))
        {
            writer.Append($"await {TypeNames.Of("MistOwnership")}.EndedAsync(");
            EmitUnmarked(expression, writer, diagnostics);
            writer.Append($", static async {ended} => {{ {DropInsertion.EndChain(ended, expression.Type, blocking: true, awaitsDrop: true)} }})");
            return true;
        }

        writer.Append($"{TypeNames.Of("MistOwnership")}.Ended(");
        EmitUnmarked(expression, writer, diagnostics);
        writer.Append($", static {ended} => {{ {DropInsertion.EndChain(ended, expression.Type, blocking: true, dropsResult: EndedValues.OwesResult(expression))} }})");
        return true;
    }
}