using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

internal static partial class PatternBinder
{
    internal static Pattern? TestRefinement(IMistType tested, SyntaxNode node, BindingContext ctx, BuilderContext context)
    {
        return ComposeRefinement(Unaliased(tested), node, refined => PredicateOfTest(refined, ctx, context));
    }

    /// <summary>
    /// Null when any predicate in the chain is unbound, rather than the predicates that did bind: see
    /// <see cref="BindRefinement"/>.
    /// </summary>
    internal static Pattern? ComposeRefinement(IMistType tested, SyntaxNode node, Func<RefinedType, Pattern?> predicateOf)
    {
        if(tested is not RefinedType refined || predicateOf(refined) is not { } own)
        {
            return null;
        }

        if(Unaliased(refined.BaseType) is not RefinedType inner)
        {
            return own;
        }

        return ComposeRefinement(inner, node, predicateOf) is { } beneath
            ? new ConjunctionPattern(node, tested, [.. Conjuncts(beneath), .. Conjuncts(own)])
            : null;
    }

    /// <summary>
    /// The declaration's predicate bound again for one test, in the scope the declaration bound it in, so every node
    /// under the test is that test's own. The declaration's binding is the one that reports and records: this one
    /// is its repeat, and what it would report or record is dropped. A type no declaration bound keeps
    /// <see cref="BindRefinement"/>'s answer.
    /// </summary>
    private static Pattern? PredicateOfTest(RefinedType refined, BindingContext ctx, BuilderContext context)
    {
        if(refined.Predicate is null || refined.PredicateScope is not { } declared)
        {
            return BindRefinement(refined, ctx, context);
        }

        Pattern? own = null;
        var again = new BindingContext(new BodyScope(declared), returnType: null);

        context.Diagnostics.Withhold(() => own = context.ProgramModel.Discarding(() => Predicate(refined.Declaration, again, context))).Discard();

        return own ?? throw new InvalidOperationException($"ICE: the predicate of {refined.Name} bound where it is declared and not under a test of it.");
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