using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;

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

    /// <summary>
    /// Comparing with the flags writes them twice, so flags that may run something are instead asked whether any of
    /// them is off in the receiver, which writes them once and keeps the receiver ahead of them.
    /// </summary>
    private static void EmitFlagRead(FlagReadExpression read, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(!IsConstantOrLocal(read.Flags))
        {
            writer.Append("(~");
            EmitSubExpression(read.Receiver, PrefixPrecedence, writer, diagnostics);
            writer.Append(" & ");
            EmitSubExpression(read.Flags, FlagsOperandPrecedence, writer, diagnostics);
            writer.Append(") == 0");
            return;
        }

        writer.Append("(");
        EmitSubExpression(read.Receiver, FlagsOperandPrecedence, writer, diagnostics);
        writer.Append(" & ");
        EmitSubExpression(read.Flags, FlagsOperandPrecedence, writer, diagnostics);
        writer.Append(") == ");
        EmitSubExpression(read.Flags, FlagsOperandPrecedence + 1, writer, diagnostics);
    }

    private static bool IsConstantOrLocal(Expression flags)
    {
        return flags switch
        {
            LocalReferenceExpression or MemberAccessExpression { Member: EnumMemberResult } => true,
            FlagsLiteralExpression literal => literal.Elements.All(IsConstantOrLocal),
            _ => false,
        };
    }
}