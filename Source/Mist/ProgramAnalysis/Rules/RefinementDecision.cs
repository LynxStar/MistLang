using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

internal static class RefinementDecision
{
    public static MistDiagnostic? Judge(
        Expression value, IMistType target, Admitted known, LiteralValue? literal = null, RealSet? real = null,
        bool onConstraint = false)
    {
        return Judge(value, target, known, literal, real, onConstraint, LiteralPredicates.MatchLimit);
    }

    internal static MistDiagnostic? Judge(
        Expression value, IMistType target, Admitted known, LiteralValue? literal, RealSet? real, bool onConstraint, TimeSpan matchLimit)
    {
        if(value.Type is ErrorType)
        {
            return null;
        }

        var considered = Considered(target, value.Type, value);

        if(considered.Count == 0 || considered.Any(constituent => Satisfied(value, constituent, known, literal, real, matchLimit)))
        {
            return null;
        }

        var first = considered[0];
        var constraint = onConstraint && Requirement.IsAnonymous(target);
        if(LiteralPredicates.Applies(first))
        {
            return LiteralPredicates.Decide(first, literal, matchLimit) == false
                ? constraint ? ProgramAnalysisDiagnostics.ConstraintViolated : ProgramAnalysisDiagnostics.RefinementViolated
                : constraint ? ProgramAnalysisDiagnostics.ConstraintUnproven : ProgramAnalysisDiagnostics.RefinementUnproven;
        }

        if(Requirement.OfType(first) is not { } required)
        {
            return constraint ? ProgramAnalysisDiagnostics.ConstraintUnproven : ProgramAnalysisDiagnostics.RefinementUnproven;
        }

        var only = Requirement.Constant(value) ?? Lengths.Exact(known);
        if(only is { } constant && !required.Values.Contains(constant))
        {
            return constraint ? ProgramAnalysisDiagnostics.ConstraintViolated : ProgramAnalysisDiagnostics.RefinementViolated;
        }

        return constraint ? ProgramAnalysisDiagnostics.ConstraintUnproven
            : Requirement.Refined(value.Type) is not null ? ProgramAnalysisDiagnostics.RefinementNotImplied
            : ProgramAnalysisDiagnostics.RefinementUnproven;
    }

    // A union member with no predicate that is the type the value enters the union as is satisfied by every such value
    // (refinement-types Requirement 10.2). A wider one is not: an int enters 'Percent | long' as an int, which no type
    // test of the union then accepts unless Percent's predicate holds, while a byte enters 'Percent | int' as an int.
    internal static List<IMistType> Considered(IMistType target, IMistType valueType, Expression? value)
    {
        var constituents = target is UnionType union ? union.Constituents : [target];
        var held = Requirement.Unrefined(valueType);
        var taking = constituents.Select(Requirement.Unrefined).Where(member => ConversionClassifier.Classify(held, member) is ConversionKind.Identity or ConversionKind.Implicit).ToList();
        var entered = taking.FirstOrDefault(member => ConversionClassifier.Classify(held, member) is ConversionKind.Identity)
            ?? taking.FirstOrDefault(member => taking.All(other => ConversionClassifier.Classify(member, other) is ConversionKind.Identity or ConversionKind.Implicit))
            ?? held;
        if(constituents.Any(constituent => Requirement.Refined(constituent) is null && ConversionClassifier.Classify(entered, constituent) is ConversionKind.Identity))
        {
            return [];
        }

        return constituents
            .Where(constituent => Requirement.Refined(constituent) is not null
                && (Accepts(constituent, valueType) || (value is not null && ConstantConversion.Fits(value, constituent))))
            .ToList();
    }

    internal static bool Accepts(IMistType constituent, IMistType valueType)
    {
        return ConversionClassifier.Classify(Requirement.Unrefined(valueType), Requirement.Unrefined(constituent)) is ConversionKind.Identity or ConversionKind.Implicit;
    }

    private static bool Satisfied(Expression value, IMistType target, Admitted known, LiteralValue? literal, RealSet? real, TimeSpan matchLimit)
    {
        // An unknown enum can hold a value outside the signed interval domain, even when the predicate covers that whole domain.
        if(known.IsEverything && Requirement.Unrefined(value.Type) is EnumType && Requirement.Refined(value.Type) is null)
        {
            return false;
        }

        if(LiteralPredicates.Applies(target))
        {
            return LiteralPredicates.Satisfied(target, value.Type, literal, value, matchLimit)
                || (LiteralPredicates.Decide(target, literal, matchLimit) is null && RealKnowledge.Satisfied(real, target));
        }

        return Requirement.OfType(target) is { } required
            ? required.Bounds.Length == 0 && known.IsSubsetOf(required.Values)
            : !Requirement.IsUnreadable(target) || ReferenceEquals(Requirement.Refined(value.Type), Requirement.Refined(target));
    }
}