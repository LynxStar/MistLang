using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// Report only proven missing values. <see cref="FiniteCoverage"/> gives no verdict for an unreadable arm;
/// on unbounded inputs only guarded or constant arms prove a gap, since finitely many constants cannot cover it.
/// For unions, the constituent check considers an arm's pattern independently of its guard.
/// Type tests must cover the constituent's type. For other patterns, a possible match leaves the verdict open.
/// </summary>
internal sealed class ExhaustivenessAnalyzer : IProgramAnalyzer
{
    public string Id => "exhaustiveness-checking";

    public MistDiagnostic? OptionalRule => ProgramAnalysisDiagnostics.SwitchNotExhaustive;

    public void Analyze(AnalysisContext context)
    {
        foreach(var node in context.Nodes)
        {
            if(node is SwitchExpression switchExpression && Missing(switchExpression, context.Model.TypeInterner) is { Count: > 0 } missing)
            {
                context.Report(
                    ProgramAnalysisDiagnostics.SwitchNotExhaustive,
                    switchExpression.Node,
                    [switchExpression.Scrutinee],
                    new SequenceValue(SlotKind.Name, [.. missing.Select(item => new NameValue(item))]));
            }
        }
    }

    internal static MistDiagnostic? Finding(SwitchExpression switchExpression, TypeInterner? interner = null)
    {
        return Missing(switchExpression, interner) is { Count: > 0 } ? ProgramAnalysisDiagnostics.SwitchNotExhaustive : null;
    }

    internal static IReadOnlyList<string>? Missing(SwitchExpression switchExpression, TypeInterner? interner = null)
    {
        var scrutinee = switchExpression.Scrutinee.Type;
        var arms = switchExpression.Arms;

        if(arms.Any(arm => arm.Pattern.NarrowedType is ErrorType))
        {
            return null;
        }

        var unguarded = Flatten(arms.Where(arm => arm.Guard is null).Select(arm => arm.Pattern)).ToList();

        if(unguarded.Any(pattern => CoversAll(pattern, scrutinee)))
        {
            return null;
        }

        return scrutinee switch
        {
            UnionType union
                => MissingUnion(union, arms, interner),
            _ => FiniteCoverage.Missing(scrutinee, unguarded) ?? (OnlyConstants(arms) ? ["_"] : null),
        };
    }

    private static IReadOnlyList<string> MissingUnion(UnionType union, IReadOnlyList<SwitchArm> arms, TypeInterner? interner)
    {
        var patterns = Flatten(arms.Select(arm => arm.Pattern)).ToList();
        return [.. union.Constituents
            .Where(constituent => !patterns.Any(pattern => CoversOrMayMatch(pattern, constituent, interner)))
            .Select(TypeDisplay.Mist)];
    }

    private static bool CoversAll(Pattern pattern, IMistType scrutinee)
    {
        return pattern is CatchAllPattern
            || (pattern is TypeTestPattern { Refinement: null } test
                && ConversionRelation.IsIdentity(test.NarrowedType, scrutinee));
    }

    private static bool CoversOrMayMatch(Pattern pattern, IMistType constituent, TypeInterner? interner)
    {
        return pattern switch
        {
            TypeTestPattern test => CoversType(constituent, test.NarrowedType),
            TuplePattern { Constituent: { } selected } => ReferenceEquals(selected, constituent) || ConversionRelation.IsIdentity(selected, constituent),
            ComparisonPattern comparison => !OptionalUnion.IsVoid(constituent) && Comparability.Compares(comparison, constituent, interner),
            _ => true,
        };
    }

    private static bool CoversType(IMistType constituent, IMistType tested)
    {
        if(ReferenceEquals(constituent, tested) || ConversionRelation.IsIdentity(constituent, tested))
        {
            return true;
        }

        if(!PatternAnalyzer.IsAlways(Requirement.Unrefined(constituent), Requirement.Unrefined(tested)))
        {
            return false;
        }

        return Requirement.Refined(tested) is null
            || (Requirement.OfType(tested) is { Bounds.Length: 0 } target
                && Requirement.OfType(constituent) is { Bounds.Length: 0 } source
                && source.Values.IsSubsetOf(target.Values));
    }

    private static bool OnlyConstants(IReadOnlyList<SwitchArm> arms)
    {
        return arms.All(arm => arm.Guard is not null
            || Flatten([arm.Pattern]).All(pattern => pattern is ComparisonPattern { Kind: ComparisonKind.Equal }));
    }

    private static IEnumerable<Pattern> Flatten(IEnumerable<Pattern> patterns)
    {
        foreach(var pattern in patterns)
        {
            if(pattern is DisjunctionPattern disjunction)
            {
                foreach(var operand in Flatten(disjunction.Operands))
                {
                    yield return operand;
                }
            }
            else
            {
                yield return pattern;
            }
        }
    }
}