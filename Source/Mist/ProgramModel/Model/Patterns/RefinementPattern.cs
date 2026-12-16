using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.ProgramModel.Model.Patterns;

internal static class RefinementPattern
{
    /// <summary>
    /// Null when any predicate in the chain is unbound, because
    /// a partial chain would admit values the refinement excludes.
    /// </summary>
    internal static Pattern? Compose(IMistType tested, SyntaxNode node, Func<RefinedType, Pattern?> predicateOf)
    {
        if(Unaliased(tested) is not RefinedType refined || predicateOf(refined) is not { } own)
        {
            return null;
        }

        if(Unaliased(refined.BaseType) is not RefinedType inner)
        {
            return own;
        }

        return Compose(inner, node, predicateOf) is { } beneath
            ? new ConjunctionPattern(node, refined, [.. Conjuncts(beneath), .. Conjuncts(own)])
            : null;
    }

    private static IEnumerable<Pattern> Conjuncts(Pattern pattern)
    {
        return pattern is ConjunctionPattern conjunction ? conjunction.Operands : [pattern];
    }

    private static IMistType Unaliased(IMistType type)
    {
        return type is TypeAlias { AliasedType: { } aliased } ? Unaliased(aliased) : type;
    }
}