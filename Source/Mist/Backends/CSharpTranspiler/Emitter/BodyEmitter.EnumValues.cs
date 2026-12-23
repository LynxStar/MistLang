using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    [ThreadStatic]
    private static IReadOnlySet<MemberAccessExpression>? inlinedVariants;

    [ThreadStatic]
    private static IReadOnlySet<EnumType>? demandedEnums;

    public static void EmitEnumValue(
        Expression value, IMistType? underlying, IReadOnlySet<MemberAccessExpression> inlined, IReadOnlySet<EnumType> demanded, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var (enclosing, enclosingDemanded) = (inlinedVariants, demandedEnums);
        (inlinedVariants, demandedEnums) = (inlined, demanded);

        try
        {
            EmitUnderlying(value, underlying, writer, diagnostics);
        }
        finally
        {
            (inlinedVariants, demandedEnums) = (enclosing, enclosingDemanded);
        }
    }

    private static void EmitUnderlying(Expression value, IMistType? underlying, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        EmitEntering(value, ClrEnumNumber.Has(value.Type) ? underlying : null, writer, diagnostics);
    }

    private static string? DemandedVariant(MemberAccessExpression read)
    {
        return read.Member is EnumMemberResult { DeclaringType: EnumType declaring, Member: var variant } && demandedEnums?.Contains(declaring) == true
            ? EnumDemandEmitter.Call(declaring, variant)
            : null;
    }

    private static EnumMember? InlinedVariant(MemberAccessExpression read)
    {
        return inlinedVariants?.Contains(read) == true ? ((EnumMemberResult)read.Member!).Member : null;
    }
}