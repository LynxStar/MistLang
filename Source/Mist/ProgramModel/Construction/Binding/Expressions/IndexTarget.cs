using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

/// <summary>
/// An index is written against the one parameter type the receiver's indexers give it, as an argument is against
/// its parameter. An element access also takes an Index or a Range where its indexer takes a position, and a
/// switch is the one form a target retypes, so a switch that is an Index or a Range of itself stays one.
/// Where the indexers give no one type, none is chosen until the index is bound, and the target of the position
/// the element access sits in stands in. The index keeps it where it is an indexer's own parameter and the index
/// written against it has that very type, where the index cannot be written without a target, and where no
/// indexer takes what it is without one. Otherwise it is written without a target, and a switch then against the
/// parameter of the indexer that takes it. A switch has the type of its target whatever its arms are, so its
/// arms are asked instead, and each trial declares into a scope of its own, so a pattern's binding is not met a
/// second time by the binding that follows it.
/// </summary>
internal static class IndexTarget
{
    internal static Expression Bind(ExpressionNode expression, IMistType receiverType, BindingContext ctx, BuilderContext context)
    {
        var written = ArgumentBinder.Unparenthesized(expression);
        if(ArgumentBinder.PrimaryOf(written) is TupleLiteralExpressionPrimaryNode tuple)
        {
            using(ctx.PushTargetType(null))
            {
                return ArgumentBinder.BindUnsettledTuple(tuple, ctx, context);
            }
        }

        var interner = context.ProgramModel.TypeInterner;
        var parameterType = Indexability.SoleParameterType(receiverType, interner);
        if(parameterType is null && written is LambdaFormExpressionNode)
        {
            return ExpressionBinder.BindExpression(expression, ctx, context);
        }

        var unchosen = parameterType is null && (ctx.TargetType is not null || ctx.TargetTypeIsFailed);
        var indexers = unchosen ? Indexability.Indexers(receiverType) : [];
        if(unchosen && EnclosingTargetIsAnIndexersOwn(expression, receiverType, indexers, ctx, context))
        {
            return ExpressionBinder.BindExpression(expression, ctx, context);
        }

        var alone = unchosen || (parameterType is not null && HoldsSwitch(expression)) ? Trial(expression, ctx, context, targeted: false) : null;
        var positional = alone is { Type: var own } && (Indexability.IsIndex(own) || Indexability.IsRange(own));

        if(unchosen)
        {
            var choice = alone is null || positional || indexers.Count == 0 ? null : Indexability.Select(indexers, receiverType, alone, context);
            if(alone is null || choice is { Selected: null, Ambiguous.Count: 0 })
            {
                return ExpressionBinder.BindExpression(expression, ctx, context);
            }

            parameterType = HoldsSwitch(expression) ? Indexability.WrittenAgainst(choice, interner) : null;
        }

        using(ctx.PushTargetType(positional ? null : parameterType))
        {
            return ExpressionBinder.BindExpression(expression, ctx, context);
        }
    }

    private static bool EnclosingTargetIsAnIndexersOwn(
        ExpressionNode expression, IMistType receiverType, IReadOnlyList<Indexer> indexers, BindingContext ctx, BuilderContext context)
    {
        return ctx.TargetType is { } enclosing
            && Indexability.Taking(receiverType, enclosing, context.ProgramModel.TypeInterner) is { } taking
            && Trial(expression, ctx, context, targeted: true) is { } targeted
            && Yields(targeted, enclosing)
            && ReferenceEquals(Indexability.Select(indexers, receiverType, targeted, context).Selected, taking);
    }

    private static bool Yields(Expression value, IMistType type)
    {
        return value is SwitchExpression selection
            ? selection.Arms.All(arm => Yields(arm.Result, type))
            : ReferenceEquals(value.Type, type);
    }

    private static Expression? Trial(ExpressionNode expression, BindingContext ctx, BuilderContext context, bool targeted)
    {
        Expression bound = null!;
        var enclosing = ctx.Scope;
        ctx.Scope = new BodyScope(enclosing);

        try
        {
            using(ctx.PushTargetType(targeted ? ctx.TargetType : null, targeted && ctx.TargetTypeIsFailed, targeted ? ctx.TupleTargetElements : null))
            {
                var trial = context.Diagnostics.Withhold(() => bound = context.ProgramModel.Discarding(
                    () => ExpressionBinder.BindExpression(expression, ctx, context)));
                var failed = trial.Occurrences.Any(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error) || PriorFailure.Of(bound);
                trial.Discard();

                return failed ? null : bound;
            }
        }
        finally
        {
            ctx.Scope = enclosing;
        }
    }

    private static bool HoldsSwitch(SyntaxNode node)
    {
        return node is SwitchExpressionSuffixPostfixSuffixNode || node.Children().Any(child => child is not null && HoldsSwitch(child));
    }
}