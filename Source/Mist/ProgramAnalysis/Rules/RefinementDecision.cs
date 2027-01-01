using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Facts;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

internal readonly record struct RefinementEvidence(
    RefinementCandidate Candidate, RefinementStatus Status, Admitted Known, Proof? Proof, LiteralValue? Violation = null)
{
    public bool Holds => Status is RefinementStatus.Proven or RefinementStatus.RefusedDeclaration;
}

internal readonly record struct RefinementChoice(IMistType? Selected, IMistType? Spelled, RefinementEvidence? Evidence, IMistType? StoredTarget = null)
{
    public RefinementEvidence? Failure => Evidence is { Holds: false } failed ? failed : null;
}

internal static class RefinementDecision
{
    public static bool Satisfies(Expression value, IMistType refinement)
    {
        var known = Requirement.Constant(value) is { } constant ? Admitted.Exactly(constant) : Requirement.ValuesOf(value.Type) ?? Admitted.Everything;

        return Judge(value, refinement, known, LiteralValue.Of(value)) is null;
    }

    public static MistDiagnostic? Judge(
        Expression value, IMistType target, Admitted known, LiteralValue? literal = null, RealSet? real = null,
        bool onConstraint = false, TimeSpan? matchLimit = null)
    {
        return Judge(value, target, known, literal, real, onConstraint, matchLimit ?? LiteralPredicates.MatchLimit, PlainEntry.Factory, out _);
    }

    public static MistDiagnostic? Judge(
        Expression value, IMistType target, Admitted known, LiteralValue? literal, RealSet? real, bool onConstraint, TimeSpan matchLimit,
        PlainEntry plain, out IMistType? spelled)
    {
        if(value.Type is ErrorType)
        {
            spelled = null;
            return null;
        }

        var destination = RefinementDestination.Bind(value, target);
        var choice = Choose(destination, known, literal, real, matchLimit, plain);
        spelled = choice.Spelled;
        if(choice.Failure is not { } failure)
        {
            return null;
        }

        var constraint = onConstraint && Requirement.IsAnonymous(target);
        if(failure.Status == RefinementStatus.Violated)
        {
            return constraint ? ProgramAnalysisDiagnostics.ConstraintViolated : ProgramAnalysisDiagnostics.RefinementViolated;
        }

        return constraint ? ProgramAnalysisDiagnostics.ConstraintUnproven
            : failure.Candidate.Required is not null && !LiteralPredicates.Applies(failure.Candidate.Type) && Requirement.Refined(value.Type) is not null
                ? ProgramAnalysisDiagnostics.RefinementNotImplied
                : ProgramAnalysisDiagnostics.RefinementUnproven;
    }

    public static RefinementChoice Choose(
        RefinementDestination destination, Admitted known, LiteralValue? literal, RealSet? real, TimeSpan matchLimit, PlainEntry plain,
        Func<RefinementCandidate, Proof?>? prove = null, Func<Requirement, bool>? satisfies = null, bool stored = false)
    {
        if(destination.Candidates.Count == 0)
        {
            return default;
        }

        var value = destination.Value;
        var conversion = destination.Conversion;
        var route = conversion is not null && value is not null ? PlainConstituent.Select(value, conversion.Target, plain, conversion) : default;
        var choosesEntry = plain == PlainEntry.Conversion && conversion is not null && value is not ImplicitConversionExpression { Operator: not null };
        List<RefinementEvidence>? proven = null;
        RefinementEvidence? failure = null;
        RefinementEvidence? converted = null;

        foreach(var candidate in destination.Candidates)
        {
            var evidence = Check(candidate, destination.Source, value, known, literal, real, matchLimit, prove?.Invoke(candidate), destination.Closed ? null : satisfies);
            if(ReferenceEquals(candidate.Type, route.Converted))
            {
                converted = evidence;
            }

            if(evidence.Holds)
            {
                if(!choosesEntry || ReferenceEquals(candidate.Type, route.Converted))
                {
                    return new(candidate.Type, null, evidence);
                }

                (proven ??= []).Add(evidence);
            }
            else if(failure is null || (evidence.Proof is Exhausted && failure.Value.Proof is not Exhausted))
            {
                failure = evidence;
            }
        }

        if(proven is not null)
        {
            if(route.Converted is { } entered)
            {
                if(Requirement.Refined(entered) is null)
                {
                    return new(entered, null, null);
                }

                if(stored)
                {
                    return new(null, null, converted, entered);
                }
            }

            var preferred = PlainConstituent.Preferred(destination.Source, proven.ConvertAll(result => result.Candidate.Type));
            var winner = preferred is null ? proven[0] : proven.First(result => ReferenceEquals(result.Candidate.Type, preferred));
            return new(winner.Candidate.Type, winner.Candidate.Type, winner);
        }

        if(conversion is not null && value is not null
            && PlainConstituent.Admits(conversion.Target, value, plain, route.Taken) is ({ } admitted, var spelled))
        {
            return new(admitted, spelled, null);
        }

        return new(null, null, failure);
    }

    private static RefinementEvidence Check(
        RefinementCandidate candidate, IMistType source, Expression? value, Admitted known, LiteralValue? literal, RealSet? real, TimeSpan matchLimit,
        Proof? proof, Func<Requirement, bool>? satisfies)
    {
        if(proof is Proven)
        {
            return new(candidate, RefinementStatus.Proven, known, proof);
        }

        // An unknown enum can hold a value outside the signed interval domain, even when the predicate covers that whole domain.
        var unknownEnum = satisfies is null && known.IsEverything && EnumClosings.Declared(Requirement.Unrefined(source)) is not null && Requirement.Refined(source) is null;
        var target = candidate.Type;
        if(LiteralPredicates.Applies(target))
        {
            var status = LiteralPredicates.Judge(target, source, literal, value, matchLimit);
            if(status == RefinementStatus.Violated)
            {
                return new(candidate, status, known, proof, literal);
            }

            if(unknownEnum)
            {
                return new(candidate, RefinementStatus.Unproven, known, proof);
            }

            if(status == RefinementStatus.Unproven && RealKnowledge.Satisfied(real, target))
            {
                status = RefinementStatus.Proven;
            }

            return new(candidate, status, known, proof);
        }

        if(candidate.Required is { } required)
        {
            if(!unknownEnum && (satisfies?.Invoke(required) ?? (required.Bounds.Length == 0 && known.IsSubsetOf(required.Values))))
            {
                return new(candidate, RefinementStatus.Proven, known, proof);
            }

            var status = required.Violating(value, known) is null ? RefinementStatus.Unproven : RefinementStatus.Violated;
            return new(candidate, status, known, proof);
        }

        if(!unknownEnum && !Requirement.Stated(target))
        {
            return new(candidate, RefinementStatus.RefusedDeclaration, known, proof);
        }

        var trusted = !unknownEnum && (Requirement.Refined(target) is not { } refinement || ReferenceEquals(Requirement.Refined(source), refinement));
        return new(candidate, trusted ? RefinementStatus.Proven : RefinementStatus.Unproven, known, proof);
    }
}