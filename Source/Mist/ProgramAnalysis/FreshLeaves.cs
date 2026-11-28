using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.ProgramAnalysis;

/// <summary>
/// The values a lend makes for itself: every value the expression can select is created there, so the caller holds a
/// temporary for the lend and nothing else names it. A selection with one leaf that names storage is not fresh as a whole.
/// A replaced value is the exchange's (ownership-v3 Requirement 8), and a .NET result refused at its call is already
/// reported there.
/// </summary>
internal static class FreshLeaves
{
    public static IReadOnlyList<Expression> Of(Expression expression)
    {
        var leaves = OwnershipAnalyzer.Selected(expression).ToList();
        return leaves.Count != 0 && leaves.TrueForAll(Lendable) ? leaves : [];
    }

    public static bool All(Expression expression)
    {
        return Of(expression).Count != 0;
    }

    private static bool Lendable(Expression leaf)
    {
        return leaf switch
        {
            ReplaceExpression or InvocationExpression { Signature.Modifiers.IsRef: true } => false,
            _ when ClrBoundary.RefusedResult(leaf, OwnedSlots.Clones) => false,
            CloneExpression clone => !LocalOwnership.IsElided(clone),
            InvocationExpression or NewExpression or DefaultExpression => true,
            _ => LocalOwnership.Fresh(leaf),
        };
    }
}