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
/// on unbounded inputs only guarded, constant or narrower-type arms prove a gap, since finitely many cannot cover it.
/// For unions, a guarded arm covers no constituent (switch-expressions Requirement 6.5), and each constituent is
/// judged as a scrutinee of its own over the arms <see cref="ConstituentCoverage"/> finds reaching it.
/// A type test covers the constituent's type, or is read for the part its refinement admits. One that does
/// neither covers nothing alone, and beside other arms leaves the constituent unjudged, since it may hold what they miss.
/// Constant arms alone prove a gap only in a string, an unsigned 64-bit or a real type, which has more values than any switch has arms.
/// <para>
/// A type test that differs from the type it meets only in a dependent slot compares the slot when the
/// program runs, and is emitted as a `when` (runtime-dependent-values Requirement 9.2), so it is read as a
/// guard: it covers that type only where the two slots are one refinement -- the same capture, literal,
/// refinement argument or parameter -- and otherwise leaves the type
/// to the other arms, so `Ring&lt;n&gt;` over `Ring&lt;m&gt; | string` leaves `Ring&lt;m&gt;` missing.
/// </para>
/// </summary>
internal sealed class ExhaustivenessAnalyzer : IProgramAnalyzer
{
    public string Id => "exhaustiveness-checking";

    public MistDiagnostic? OptionalRule => ProgramAnalysisDiagnostics.SwitchNotExhaustive;

    public void Analyze(AnalysisContext context)
    {
        foreach(var node in context.Nodes)
        {
            if(node is SwitchExpression switchExpression
                && Missing(switchExpression, context.Model.TypeInterner) is { Count: > 0 } missing)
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
                => MissingUnion(union, unguarded, interner),
            _ => FiniteCoverage.Missing(scrutinee, unguarded, interner) ?? (OnlyBounded(arms, scrutinee) ? ["_"] : null),
        };
    }

    private static IReadOnlyList<string> MissingUnion(UnionType union, IReadOnlyList<Pattern> patterns, TypeInterner? interner)
    {
        return [.. union.Constituents.Where(constituent => Misses(constituent, patterns, interner)).Select(TypeDisplay.Mist)];
    }

    private static bool Misses(IMistType constituent, IReadOnlyList<Pattern> patterns, TypeInterner? interner)
    {
        var reading = new List<Pattern>();

        foreach(var pattern in patterns)
        {
            var reach = pattern switch
            {
                TuplePattern { Constituent: { } selected }
                    => ReferenceEquals(selected, constituent) || ConversionRelation.IsIdentity(selected, constituent) ? ConstituentReach.Whole : ConstituentReach.None,
                _ => ConstituentCoverage.Of(pattern, constituent, interner),
            };

            if(reach == ConstituentReach.Whole)
            {
                return false;
            }

            if(reach == ConstituentReach.Read)
            {
                reading.Add(pattern);
            }
        }

        if(FiniteCoverage.Missing(constituent, reading, interner, held: true) is { } missing)
        {
            return missing.Count > 0;
        }

        var untested = reading.Where(pattern => pattern is not TypeTestPattern).ToList();

        return untested.Count == 0 || (untested.Count == reading.Count && IsUnbounded(constituent) && untested.TrueForAll(IsConstant));
    }

    private static bool IsUnbounded(IMistType constituent)
    {
        return Requirement.Refined(constituent) is null && MatchedValues.Domain(constituent) is null && !Comparability.IsIndeterminate(constituent)
            && (MatchedValues.Scalar(constituent) is not null || Requirement.Unrefined(constituent).FullyQualifiedName == WellKnownTypes.String.FullyQualifiedName);
    }

    private static bool CoversAll(Pattern pattern, IMistType scrutinee)
    {
        return pattern is CatchAllPattern
            || (pattern is TypeTestPattern { Refinement: null } test
                && (ConversionRelation.IsIdentity(test.NarrowedType, scrutinee)
                    || (ConversionClassifier.AgreesUpToProof(scrutinee, test.NarrowedType) && !SlotIdentity.Compares(scrutinee, test.NarrowedType))));
    }

    private static bool OnlyBounded(IReadOnlyList<SwitchArm> arms, IMistType scrutinee)
    {
        return arms.All(arm => arm.Guard is not null
            || Flatten([arm.Pattern]).All(pattern => IsConstant(pattern)
                || (pattern is TypeTestPattern test && SlotIdentity.Compares(scrutinee, test.NarrowedType))
                || FiniteCoverage.TestsNarrower(scrutinee, pattern)));
    }

    private static bool IsConstant(Pattern pattern)
    {
        return pattern is ComparisonPattern { Kind: ComparisonKind.Equal };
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