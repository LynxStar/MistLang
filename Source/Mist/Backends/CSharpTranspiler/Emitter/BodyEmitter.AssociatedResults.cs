using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private static bool RestoresCallResult(Expression expression)
    {
        return expression is InvocationExpression { Method: { Modifiers.IsRef: false } method }
            && SlotLift.RestoresResult((method.SourceDeclaration ?? method).ReturnType, expression.Type);
    }

    private static bool EmitRestoredCallResult(Expression expression, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(!RestoresCallResult(expression))
        {
            return false;
        }

        writer.Append($"(({TypeNameEmitter.Emit(expression.Type)})(");
        EmitUnmarkedValue(expression, writer, diagnostics);
        writer.Append("))");
        return true;
    }
}