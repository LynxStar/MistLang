using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// Whether a value enters a union as a constituent that states no refinement, so that it owes no proof.
/// Accepting the value is not enough: emission enters an <c>int</c> into <c>Small | long</c> as the
/// <c>int</c>-based Small, unproven. The plain constituent has to be the value's own type, or share its
/// type with every refined constituent the value could enter instead.
/// </summary>
internal static class PlainConstituent
{
    public static bool Takes(IMistType target, Expression value)
    {
        if(target is not UnionType union || value.Type is ErrorType)
        {
            return false;
        }

        var reached = union.Constituents.Where(constituent => Converts(value.Type, constituent) is ConversionKind.Identity or ConversionKind.Implicit).ToList();
        var plain = reached.Where(constituent => Requirement.Refined(constituent) is null).ToList();

        return plain.Exists(constituent => Converts(value.Type, constituent) is ConversionKind.Identity)
            || (plain.Count > 0 && reached.Except(plain).All(refined => plain.Exists(constituent => Converts(refined, constituent) is ConversionKind.Identity)));
    }

    private static ConversionKind Converts(IMistType from, IMistType to)
    {
        return ConversionClassifier.Classify(Requirement.Unrefined(from), Requirement.Unrefined(to));
    }
}