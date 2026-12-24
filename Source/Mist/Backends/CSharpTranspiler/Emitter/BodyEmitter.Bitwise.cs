using Mist.Common.Diagnostics;
using Mist.ProgramModel;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private static string RenderBitwise(BinaryExpression binary, DiagnosticBag diagnostics)
    {
        var type = TypeNameEmitter.Emit(binary.Type);
        var left = Render(binary.Left, diagnostics);
        var right = Render(binary.Right, diagnostics);
        var countType = BitwiseOperators.IsShift(binary.OperatorKind) ? "int" : type;
        return $"unchecked(({type})((({type})({left})) {MapBinaryOperator(binary.OperatorKind)} (({countType})({right}))))";
    }
}