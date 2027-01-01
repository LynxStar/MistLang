using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// Report only proven missing values. <see cref="FiniteCoverage"/> gives no verdict for an unreadable arm;
/// on unbounded inputs only guarded, constant or narrower-type arms prove a gap, since finitely many cannot cover it.
/// For unions, a guarded arm covers no constituent (switch-expressions Requirement 6.5), and each constituent is
/// judged as a scrutinee of its own over the arms <see cref="PatternReading"/> finds reaching it.
/// A type test covers the constituent's type, or is read for the part its refinement admits. One that does
/// neither covers nothing alone, and beside other arms leaves the constituent unjudged, since it may hold what they miss.
/// Constant arms alone prove a gap only in a string, an unsigned 64-bit or a real type, which has more values than any switch has arms.
/// <para>
/// A type test that differs from the type it meets only in a dependent slot is emitted as a `when` that compares the slot
/// when the program runs (runtime-dependent-values Requirement 9.2), so it is read as a guard: it covers that type only
/// where the two slots are one refinement -- the same capture, literal, refinement argument or parameter -- and otherwise
/// leaves the type to the other arms.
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

        var unguarded = arms.Where(arm => arm.Guard is null)
            .SelectMany(arm => PatternReading.Of(arm.Pattern, scrutinee).Alternatives()).ToList();

        if(unguarded.Exists(pattern => pattern.CoversAllAt(scrutinee)))
        {
            return null;
        }

        return scrutinee is UnionType union
            ? [.. union.Constituents.Where(constituent => Misses(constituent, unguarded, interner)).Select(TypeDisplay.Mist)]
            : FiniteCoverage.Remaining(scrutinee, unguarded, interner) ?? (unguarded.TrueForAll(Bounded) ? ["_"] : null);
    }

    private static bool Misses(IMistType constituent, IReadOnlyList<PatternReading> patterns, TypeInterner? interner)
    {
        var reading = new List<PatternReading>();

        foreach(var pattern in patterns)
        {
            switch(pattern.Reach(constituent, interner))
            {
                case ConstituentReach.Whole:
                    return false;

                case ConstituentReach.Read or ConstituentReach.Unknown:
                    reading.Add(pattern);
                    break;
            }
        }

        if(FiniteCoverage.Remaining(constituent, reading, interner, held: true) is { } missing)
        {
            return missing.Count > 0;
        }

        return reading.TrueForAll(pattern => pattern is PatternReading.TypeCheck)
            || (FiniteCoverage.IsUnbounded(constituent) && reading.TrueForAll(pattern => pattern.IsConstant));
    }

    private static bool Bounded(PatternReading pattern)
    {
        return pattern.IsConstant || (pattern is PatternReading.TypeCheck check && SlotIdentity.Compares(pattern.Input, check.Test.NarrowedType))
            || FiniteCoverage.TestsNarrower(pattern.Input, pattern);
    }
}