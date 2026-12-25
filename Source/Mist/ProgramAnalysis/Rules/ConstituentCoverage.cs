using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

internal enum ConstituentReach
{
    None,
    Whole,
    Read,
}

/// <summary>
/// What one pattern says about one constituent of the union it meets. <see cref="ConstituentReach.None"/> is a pattern
/// no value of the constituent passes, or a plain test of another type, since finitely many of those cannot cover it.
/// <see cref="ConstituentReach.Read"/> leaves the pattern to <see cref="FiniteCoverage"/>, read against the constituent
/// alone, and so keeps the verdict open wherever that cannot read it.
/// </summary>
internal static class ConstituentCoverage
{
    public static ConstituentReach Of(Pattern pattern, IMistType constituent, TypeInterner? interner)
    {
        switch(pattern)
        {
            case CatchAllPattern:
                return ConstituentReach.Whole;

            case TypeTestPattern test:
                return Covers(constituent, test) ? ConstituentReach.Whole
                    : IsPlain(test, constituent) || IsApart(test, constituent) ? ConstituentReach.None
                    : ConstituentReach.Read;

            case ComparisonPattern comparison:
                return !OptionalUnion.IsVoid(constituent) && Comparability.Compares(comparison, constituent, interner) ? ConstituentReach.Read : ConstituentReach.None;

            case TuplePattern { IsFailed: false } or ListPattern { IsFailed: false } when OptionalUnion.IsVoid(constituent):
                return ConstituentReach.None;

            case PropertyPattern { IsFailed: false } property when OptionalUnion.IsVoid(constituent):
                return property.TypeTest is { } tested && Of(tested, constituent, interner) == ConstituentReach.Whole ? ConstituentReach.Read : ConstituentReach.None;

            case ConjunctionPattern conjunction:
                {
                    var operands = conjunction.Operands.Select(operand => Of(operand, constituent, interner)).ToList();

                    return operands.Contains(ConstituentReach.None) ? ConstituentReach.None
                        : operands.TrueForAll(reach => reach == ConstituentReach.Whole) ? ConstituentReach.Whole
                        : ConstituentReach.Read;
                }

            case DisjunctionPattern disjunction:
                {
                    var operands = disjunction.Operands.Select(operand => Of(operand, constituent, interner)).ToList();

                    return operands.Contains(ConstituentReach.Whole) ? ConstituentReach.Whole
                        : operands.TrueForAll(reach => reach == ConstituentReach.None) ? ConstituentReach.None
                        : ConstituentReach.Read;
                }

            default:
                return ConstituentReach.Read;
        }
    }

    public static bool Covers(IMistType constituent, TypeTestPattern test)
    {
        return !SlotIdentity.Compares(constituent, test.NarrowedType) && CoversType(constituent, test.NarrowedType);
    }

    private static bool IsPlain(TypeTestPattern test, IMistType constituent)
    {
        return test is { Refinement: null, IsFailed: false, TupleSlotConstituents.Count: 0, NarrowedType: not ErrorType }
            && Requirement.Refined(test.NarrowedType) is null
            && !Comparability.IsIndeterminate(test.NarrowedType)
            && !SlotIdentity.Compares(constituent, test.NarrowedType);
    }

    private static bool IsApart(TypeTestPattern test, IMistType constituent)
    {
        return test is { IsFailed: false, NarrowedType: not ErrorType }
            && MatchedValues.Scalar(constituent) is not null
            && !Comparability.IsIndeterminate(constituent)
            && !Comparability.IsIndeterminate(test.NarrowedType)
            && !PatternAnalyzer.IsAlways(Requirement.Unrefined(constituent), Requirement.Unrefined(test.NarrowedType));
    }

    private static bool CoversType(IMistType constituent, IMistType tested)
    {
        // A Result payload pattern naming a union payload whole covers each constituent it names.
        if(ReferenceEquals(constituent, tested) || ConversionRelation.IsIdentity(constituent, tested)
            || (tested is UnionType payload && payload.Constituents.Any(part => ReferenceEquals(part, constituent))))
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
}