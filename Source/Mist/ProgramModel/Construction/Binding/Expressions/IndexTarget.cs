using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

/// <summary>
/// An index is written as the position its element access sits in has it written. Where the receiver's indexers
/// take different types, an index that has no type of its own and that neither the position nor its own reading
/// settles is tried against each indexer's parameter, as a call tries such an argument, and is written against the
/// parameter of the one selected. Each trial declares into a scope of its own, so a pattern's binding is not met a
/// second time by the binding that follows it. The first choice reads no literal as a flags value, as a call's does not.
/// </summary>
internal static class IndexTarget
{
    internal sealed record Tried(Expression Deferred, OverloadChoice<Indexer> Choice, IMistType Parameter, bool ReadsFlags);

    internal static (Expression Index, Tried? Tried) Bind(ExpressionNode expression, IMistType receiverType, BindingContext ctx, BuilderContext context)
    {
        var (tried, wantsFlags) = ctx.Flags.Withhold(() => TryEachIndexer(expression, receiverType, ctx, context));

        if(tried is null || (wantsFlags && FlagsBinder.MisfitsLambda(tried.Choice, [tried.Deferred], ctx, context)))
        {
            if(FlagsBinder.BindIndex(expression, index => Choose(receiverType, index, ctx, context), ctx, context) is { } flags)
            {
                return (flags, null);
            }

            tried = wantsFlags ? TryReadingFlags(expression, receiverType, ctx, context) ?? tried : tried;
        }

        if(tried is null)
        {
            return (ArgumentBinder.BindIndex(expression, ctx, context), null);
        }

        using(ctx.PushTargetType(tried.Parameter))
        {
            return (ExpressionBinder.BindExpression(expression, ctx, context), tried);
        }
    }

    private static Tried? TryReadingFlags(ExpressionNode expression, IMistType receiverType, BindingContext ctx, BuilderContext context)
    {
        if(ctx.Flags.IsWithheld)
        {
            ctx.Flags.WasWanted = true;
            return null;
        }

        return ctx.Flags.ChooseAgain(() => TryEachIndexer(expression, receiverType, ctx, context));
    }

    private static OverloadChoice<Indexer>? Choose(IMistType receiverType, Expression index, BindingContext ctx, BuilderContext context)
    {
        var declared = Indexability.Indexers(receiverType);
        var reachable = ReceiverAccess.Reachable(declared, indexer => indexer.Modifiers, receiverType, ctx.Scope);
        var indexers = reachable.Count == 0 ? declared : reachable;

        return indexers.Count == 0 ? null : Select(indexers, receiverType, index, ctx, context);
    }

    private static Tried? TryEachIndexer(ExpressionNode expression, IMistType receiverType, BindingContext ctx, BuilderContext context)
    {
        if(ArgumentBinder.Deferred(ArgumentBinder.Unparenthesized(expression)) is not { } deferred)
        {
            return null;
        }

        var indexers = Indexability.Indexers(receiverType);
        if(!TakeDifferentTypes(indexers) || taken(targeted: false) || (ctx.TargetType is not null && taken(targeted: true)))
        {
            return null;
        }

        var reachable = ReceiverAccess.Reachable(indexers, indexer => indexer.Modifiers, receiverType, ctx.Scope);
        var choice = Select(reachable, receiverType, deferred, ctx, context);
        if(choice.Selected is not { ParametersList: [var taking] } selected)
        {
            return null;
        }

        var closed = choice.Substitution.Apply(taking.Type, context.ProgramModel.TypeInterner);
        var parameter = selected.Modifiers.IsIntrinsic ? ConversionRelation.Unrefined(closed) : closed;

        using(ctx.PushTargetType(parameter))
        {
            return Trial(expression, ctx, context, targeted: true) is NewExpression { Constructor: null, Arguments.Count: > 0 }
                ? null
                : new Tried(deferred, choice, parameter, ctx.Flags.IsSecondChoice);
        }

        bool taken(bool targeted)
        {
            return Trial(expression, ctx, context, targeted) is { } bound
                && Indexability.Select(indexers, receiverType, bound, context).Selected is not null;
        }
    }

    internal static OverloadChoice<Indexer> Reselect(
        IReadOnlyList<Indexer> indexers, IMistType receiverType, Tried tried, BindingContext ctx, BuilderContext context)
    {
        return tried.ReadsFlags ? ctx.Flags.ChooseAgain(select) : ctx.Flags.Withhold(select).Result;

        OverloadChoice<Indexer> select()
        {
            return Select(indexers, receiverType, tried.Deferred, ctx, context);
        }
    }

    private static OverloadChoice<Indexer> Select(
        IReadOnlyList<Indexer> indexers, IMistType receiverType, Expression deferred, BindingContext ctx, BuilderContext context)
    {
        return InAScopeOfItsOwn(ctx, () => Indexability.Select(indexers, receiverType, deferred, context, ctx));
    }

    private static bool TakeDifferentTypes(IReadOnlyList<Indexer> indexers)
    {
        var types = indexers.Where(indexer => indexer.ParametersList.Count == 1).Select(indexer => indexer.ParametersList[0].Type);
        return types.Distinct(ReferenceEqualityComparer.Instance).Skip(1).Any();
    }

    private static Expression? Trial(ExpressionNode expression, BindingContext ctx, BuilderContext context, bool targeted)
    {
        return InAScopeOfItsOwn(ctx, () =>
        {
            using(ctx.PushTargetType(targeted ? ctx.TargetType : null, targeted && ctx.TargetTypeIsFailed, targeted ? ctx.TupleTargetElements : null))
            {
                Expression bound = null!;
                var trial = context.Diagnostics.Withhold(() => bound = context.ProgramModel.Discarding(
                    () => ExpressionBinder.BindExpression(expression, ctx, context)));
                var failed = trial.Occurrences.Any(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error) || PriorFailure.Of(bound);
                trial.Discard();

                return failed ? null : bound;
            }
        });
    }

    private static T InAScopeOfItsOwn<T>(BindingContext ctx, Func<T> bind)
    {
        var enclosing = ctx.Scope;
        ctx.Scope = new BodyScope(enclosing);

        try
        {
            return bind();
        }
        finally
        {
            ctx.Scope = enclosing;
        }
    }
}