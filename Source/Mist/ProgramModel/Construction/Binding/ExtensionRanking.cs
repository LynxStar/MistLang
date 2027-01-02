using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal static class ExtensionRanking
{
    public static List<T> MostSpecific<T>(List<T> candidates, Func<T, Method?> methodOf, TypeInterner interner)
    {
        var site = new ExtensionSite(candidates.Count, i => ExtensionSlot.Of(methodOf(candidates[i])), interner);
        return new ExtensionOrder(site).MostSpecific().ConvertAll(i => candidates[i]);
    }

    public static bool Beats(Method candidate, Method incumbent, TypeInterner interner)
    {
        return Pair(ExtensionSlot.Of(candidate), ExtensionSlot.Of(incumbent), interner).Beats(0, 1);
    }

    public static bool Beats(
        ExtensionBlock candidate, TypeSubstitution candidateClosing, ExtensionBlock incumbent, TypeSubstitution incumbentClosing, TypeInterner interner)
    {
        return Pair(new(candidate, candidateClosing), new(incumbent, incumbentClosing), interner).Beats(0, 1);
    }

    public static bool SameSignature(IOverload left, IOverload right, TypeInterner interner)
    {
        return SameParameters(left, right, interner)
            && OverloadSignature.Conditions(left).SequenceEqual(OverloadSignature.Conditions(right));
    }

    public static bool SameParameters(IOverload left, IOverload right, TypeInterner interner)
    {
        return OverloadSignature.Of(left, TypeSubstitution.Empty, interner) is { } signature
            && signature == OverloadSignature.Of(right, TypeSubstitution.Empty, interner);
    }

    public static bool InDifferentNamespaces(IOverload left, IOverload right)
    {
        return ExtensionOrder.InDifferentNamespaces((left as Method)?.ReceiverBlock, (right as Method)?.ReceiverBlock);
    }

    public static bool HasRival<T>(List<T> tied, TypeInterner interner)
        where T : class, IOverload
    {
        return new ExtensionOrder(new ExtensionSite(tied.Count, i => ExtensionSlot.Of(tied[i] as Method), interner)).HasRival();
    }

    public static bool AreRivals(IOverload left, IOverload right, TypeInterner interner)
    {
        return Pair(ExtensionSlot.Of(left as Method), ExtensionSlot.Of(right as Method), interner).AreRivals(0, 1);
    }

    public static bool CloseAlike(
        ExtensionBlock left, TypeSubstitution leftClosing, ExtensionBlock right, TypeSubstitution rightClosing, TypeInterner interner)
    {
        return Pair(new(left, leftClosing), new(right, rightClosing), interner).CloseAlike(0, 1);
    }

    private static ExtensionOrder Pair(ExtensionSlot left, ExtensionSlot right, TypeInterner interner)
    {
        return new ExtensionOrder(new ExtensionSite(2, i => i == 0 ? left : right, interner));
    }

    internal static bool Admits(ExtensionBlock block, TypeSubstitution closing, TypeInterner interner, CloneDerivation clones)
    {
        return block.TypeParametersList.TrueForAll(parameter =>
        {
            var argument = new TypeArgumentClosing(parameter, closing.Apply(parameter, interner), block.DeclarationNode!, closing);
            return parameter.ConstraintsList.TrueForAll(constraint => (argument.Argument is TypeParameter
                ? ConstraintEntailment.Decide(argument, constraint, interner, clones)
                : ConstraintAnalyzer.Decide(argument, constraint, interner, clones)) is null);
        });
    }
}