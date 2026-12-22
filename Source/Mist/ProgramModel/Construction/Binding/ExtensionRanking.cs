using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

/// <summary>
/// Which of two extension blocks a receiver matches more specifically (extension-methods Requirement 11.5).
/// The receivers are compared as the use closes them, and where they close alike, by whether one pattern is an
/// instance of the other. A bare type parameter closes to the receiver itself, so its closed type says nothing
/// about how specific the block is. A block whose constraints the closing breaks beats nothing.
/// </summary>
internal static class ExtensionRanking
{
    public static List<T> MostSpecific<T>(List<T> candidates, Func<T, Method?> methodOf, TypeInterner interner)
    {
        return candidates.FindAll(candidate => methodOf(candidate) is not { } method
            || !candidates.Exists(other => methodOf(other) is { } rival && Beats(rival, method, interner)));
    }

    public static bool Beats(Method candidate, Method incumbent, TypeInterner interner)
    {
        return candidate.ReceiverBlock is { } mine && incumbent.ReceiverBlock is { } theirs
            && Beats(mine, candidate.BlockClosing, theirs, incumbent.BlockClosing, interner);
    }

    public static bool Beats(
        ExtensionBlock candidate, TypeSubstitution candidateClosing, ExtensionBlock incumbent, TypeSubstitution incumbentClosing, TypeInterner interner)
    {
        if(ReferenceEquals(candidate, incumbent) || candidate.ResolvedReceiverType is not { } mine || incumbent.ResolvedReceiverType is not { } theirs)
        {
            return false;
        }

        var mineClosed = candidateClosing.Apply(mine, interner);
        var theirsClosed = incumbentClosing.Apply(theirs, interner);

        if(!ConversionRelation.IsWithin(mineClosed, theirsClosed))
        {
            return false;
        }

        var narrower = ConversionRelation.IsWithin(theirsClosed, mineClosed)
            ? IsInstance(mine, incumbent, interner) && !IsInstance(theirs, candidate, interner)
            : mine is not TypeParameter;

        return narrower && Admits(candidate, candidateClosing, interner);
    }

    public static bool SameSignature(IOverload left, IOverload right, TypeInterner interner)
    {
        return OverloadSignature.Of(left, TypeSubstitution.Empty, interner) is { } signature
            && signature == OverloadSignature.Of(right, TypeSubstitution.Empty, interner)
            && OverloadSignature.Conditions(left).SequenceEqual(OverloadSignature.Conditions(right));
    }

    private static bool IsInstance(IMistType pattern, ExtensionBlock general, TypeInterner interner)
    {
        var receiver = general.ResolvedReceiverType!;

        if(general.TypeParametersList.Count > 0)
        {
            if(TypeArgumentInference.Unify(receiver, pattern, general.TypeParametersList) is not { } arguments)
            {
                return false;
            }

            receiver = TypeSubstitution.ForParameters(general.TypeParametersList, arguments).Apply(receiver, interner);
        }

        return ReferenceEquals(receiver, pattern) || ConversionRelation.IsIdentity(receiver, pattern);
    }

    private static bool Admits(ExtensionBlock block, TypeSubstitution closing, TypeInterner interner)
    {
        return block.TypeParametersList.TrueForAll(parameter =>
        {
            var argument = new TypeArgumentClosing(parameter, closing.Apply(parameter, interner), block.DeclarationNode!, closing);
            return parameter.ConstraintsList.TrueForAll(constraint => (argument.Argument is TypeParameter
                ? ConstraintEntailment.Decide(argument, constraint, interner, FlowGraphs.Shared.Clones)
                : ConstraintAnalyzer.Decide(argument, constraint, interner, FlowGraphs.Shared.Clones)) is null);
        });
    }
}