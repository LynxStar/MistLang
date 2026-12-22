using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private static readonly int FlagsOperandPrecedence = GetPrecedence(BinaryOperatorKind.Equal);

    private static void EmitFlagsLiteral(FlagsLiteralExpression literal, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(literal.Elements.Count == 0)
        {
            writer.Append($"({TypeNameEmitter.Emit(literal.Type)})0");
            return;
        }

        writer.Append("(");
        EmitList.Separated(literal.Elements, " | ", writer, element => EmitSubExpression(element, FlagsOperandPrecedence, writer, diagnostics));
        writer.Append(")");
    }
}