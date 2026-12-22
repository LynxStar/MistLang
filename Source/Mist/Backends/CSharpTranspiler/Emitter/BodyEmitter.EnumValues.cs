using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    [ThreadStatic]
    private static IReadOnlySet<MemberAccessExpression>? inlinedVariants;

    public static void EmitEnumValue(
        Expression value, IMistType? underlying, IReadOnlySet<MemberAccessExpression> inlined, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var enclosing = inlinedVariants;
        inlinedVariants = inlined;

        try
        {
            EmitUnderlying(value, underlying, writer, diagnostics);
        }
        finally
        {
            inlinedVariants = enclosing;
        }
    }

    private static void EmitUnderlying(Expression value, IMistType? underlying, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        EmitEntering(value, ClrEnumNumber.Has(value.Type) ? underlying : null, writer, diagnostics);
    }

    private static EnumMember? InlinedVariant(MemberAccessExpression read)
    {
        return inlinedVariants?.Contains(read) == true ? ((EnumMemberResult)read.Member!).Member : null;
    }
}