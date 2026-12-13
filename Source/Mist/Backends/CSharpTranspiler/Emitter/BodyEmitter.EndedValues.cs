using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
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
        LifetimeLowering.RequireRuntime();
        var ended = TemporaryName();
        writer.Append($"{TypeNames.Of("MistOwnership")}.Ended(");
        EmitUnmarked(expression, writer, diagnostics);
        writer.Append($", static {ended} => {{ {DropInsertion.EndChain(ended, expression.Type, blocking: true)} }})");
        return true;
    }
}