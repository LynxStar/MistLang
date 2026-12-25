using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Packed;

internal static class PackedGenericCasts
{
    public static void Analyze(AnalysisContext context)
    {
        var casts = context.Nodes.OfType<CastExpression>().Where(cast => cast.Operator is null
            && PackedCasts.Packed(cast.Operand.Type, cast.TargetType) is { } packed
            && TypeParameterOccurrences.In(packed).Count > 0).ToList();
        if(casts.Count == 0)
        {
            return;
        }

        var calls = ClosingSurvey.Callables(context);
        foreach(var cast in casts)
        {
            foreach(var call in calls.Where(call => ReferenceEquals(call.Target, context.ScopeOf(cast))))
            {
                Check(context, cast, call.Substitution);
            }

            foreach(var use in context.Model.ClosedTypes)
            {
                if(use.Type is ConstructedType closing && ReferenceEquals(closing.Definition, context.OwnerOf(cast)))
                {
                    Check(context, cast, TypeSubstitution.ForReceiver(closing));
                }
            }
        }
    }

    private static void Check(AnalysisContext context, CastExpression cast, TypeSubstitution substitution)
    {
        var from = Close(cast.Operand.Type, substitution);
        var to = Close(cast.TargetType, substitution);
        if(PackedCasts.Packed(from, to) is { } packed && TypeParameterOccurrences.In(packed).Count == 0
            && PackedCasts.Refusal(from, to) is { } reason && !context.HasReported(cast.Node))
        {
            context.Report(ProgramAnalysisDiagnostics.InvalidPackedStorage, cast.Node, [cast, cast.Operand],
                new TextValue($"Packed type '{TypeDisplay.Mist(packed)}': {reason}"));
        }
    }

    internal static IMistType Close(IMistType type, TypeSubstitution substitution)
    {
        if(type is MemberType { TypeParametersList.Count: > 0 } member)
        {
            type = new ConstructedType(member, [.. member.TypeParametersList]);
        }

        return substitution.Apply(type, interner: null);
    }
}