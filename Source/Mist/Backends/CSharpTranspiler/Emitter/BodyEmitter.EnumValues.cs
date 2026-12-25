using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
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
    private static EnumMemberDemand? enumDemand;

    public static void EmitEnumValue(
        Expression value, IMistType? underlying, IReadOnlySet<MemberAccessExpression> inlined, EnumMemberDemand? demand, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var (enclosing, enclosingDemand) = (inlinedVariants, enumDemand);
        (inlinedVariants, enumDemand) = (inlined, demand);

        try
        {
            EmitUnderlying(value, underlying, writer, diagnostics);
        }
        finally
        {
            (inlinedVariants, enumDemand) = (enclosing, enclosingDemand);
        }
    }

    private static void EmitUnderlying(Expression value, IMistType? underlying, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        EmitEntering(value, EnumClosings.Declared(Unaliased(TypeNameEmitter.Closed(value.Type))) is not null ? underlying : null, writer, diagnostics);
    }

    private static string? DemandedVariant(MemberAccessExpression read)
    {
        return read.Member is EnumMemberResult { Member: var variant } && enumDemand is not null ? EnumDemandEmitter.Read(variant, enumDemand) : null;
    }

    private static string? AwaitedVariant(MemberAccessExpression read)
    {
        return read.Member is EnumMemberResult { Member: var variant, DeclaringType: EnumType { Assembly.HasMistSource: true } type } ? EnumDemandEmitter.AwaitedRead(type, variant) : null;
    }

    private static EnumMember? InlinedVariant(MemberAccessExpression read)
    {
        return inlinedVariants?.Contains(read) == true ? ((EnumMemberResult)read.Member!).Member : null;
    }
}