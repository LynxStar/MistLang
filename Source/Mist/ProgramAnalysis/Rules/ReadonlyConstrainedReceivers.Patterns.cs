using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

internal readonly record struct ConstrainedRead(PatternAccess Access, TypeParameter Parameter);

internal static partial class ReadonlyConstrainedReceivers
{
    public static IReadOnlyList<ConstrainedRead> ReadsOf(FlowGraphs flowGraphs, Pattern pattern, Expression scrutinee)
    {
        var reads = new List<ConstrainedRead>();
        PatternReads.Project(pattern, scrutinee, ParameterOf(flowGraphs, scrutinee), select, includeRefinements: false);
        return reads;

        TypeParameter? select(TypeParameter? holder, PatternStep step)
        {
            if(step is PatternStep.Match match)
            {
                holder ??= Constrained(match.Pattern.NarrowedType);
            }

            if(holder is not null && step.Access is { } access)
            {
                reads.Add(new ConstrainedRead(access, holder));
            }

            return step switch
            {
                PatternStep.Member member => Constrained(member.Site.MemberType) ?? (member.PartOfHolder ? holder : null),
                PatternStep.Element element => element.Site.ScrutineeType is { } type ? Constrained(type) : null,
                PatternStep.Position position => (position.Declared is { } declared ? Constrained(declared) : null)
                    ?? (position.PartOfHolder ? holder : null) ?? ParameterOf(flowGraphs, position.StoredReference),
                _ => holder,
            };
        }
    }
}