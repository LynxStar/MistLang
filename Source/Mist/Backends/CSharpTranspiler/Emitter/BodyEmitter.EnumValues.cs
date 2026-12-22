using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    [ThreadStatic]
    private static IReadOnlySet<MemberAccessExpression>? inlinedVariants;

    public static void EmitEnumValue(
        Expression value, IReadOnlySet<MemberAccessExpression> inlined, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var enclosing = inlinedVariants;
        inlinedVariants = inlined;

        try
        {
            EmitExpression(value, writer, diagnostics);
        }
        finally
        {
            inlinedVariants = enclosing;
        }
    }

    private static EnumMember? InlinedVariant(MemberAccessExpression read)
    {
        return inlinedVariants?.Contains(read) == true ? ((EnumMemberResult)read.Member!).Member : null;
    }
}