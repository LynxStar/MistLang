using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

/// <summary>
/// An index is written as the position its element access sits in has it written, wherever that reading binds,
/// is taken as it stands by an indexer, and holds no switch arm, literal element or lambda result to a type the
/// part does not already have. Those parts are asked because a switch, a literal and a lambda take their types from
/// their target whatever they hold, so one that does not fit would owe a proof, or a conversion, that no indexer
/// asked of it.
/// Otherwise the index is written against the one parameter type the receiver's indexers give it, as an argument
/// is against its parameter, and still as the position has it where an indexer takes that reading and the index
/// cannot be written against the parameter at all. An element access also takes an Index or a Range where its
/// indexer takes a position, so a switch that is an Index or a Range of itself stays one.
/// Where the indexers give no one type, an index that has no type of its own and that neither the position nor its
/// own reading settles is tried against each indexer's parameter, as a call tries such an argument, and is written
/// against the parameter of the one selected. Any other index is written without a target, a switch then against the
/// parameter of the indexer that takes it, but the position's target stands in where the index cannot be written
/// without one and where no indexer takes what it is without one. Each trial declares into a scope of its own, so a
/// pattern's binding is not met a second time by the binding that follows it.
/// The first choice among several indexers reads no literal as a flags value, as a call's does not, and a literal
/// is never read as the flags value its position expects, since that is the element's type and not the index's.
/// </summary>
internal static class IndexTarget
{
    internal sealed record Tried(Expression Deferred, OverloadChoice<Indexer> Choice, IMistType Parameter, bool ReadsFlags);

    internal static (Expression Index, Tried? Tried) Bind(ExpressionNode expression, IMistType receiverType, BindingContext ctx, BuilderContext context)
    {
        var written = ArgumentBinder.Unparenthesized(expression);
        if(ArgumentBinder.PrimaryOf(written) is TupleLiteralExpressionPrimaryNode tuple)
        {
            using(ctx.PushTargetType(null))
            {
                return (ArgumentBinder.BindUnsettledTuple(tuple, ctx, context), null);
            }
        }

        if(FlagsBinder.IsLiteral(expression) && FlagsBinder.Target(ctx.TargetType, context) is not null)
        {
            using(ctx.PushTargetType(null))
            {
                return Bind(expression, receiverType, ctx, context);
            }
        }

        var interner = context.ProgramModel.TypeInterner;
        var parameterType = Indexability.SoleParameterType(receiverType, interner);
        if(ctx.TargetType is { } enclosing && !ReferenceEquals(enclosing, parameterType))
        {
            var known = ctx.IndexReadings.Known(expression, enclosing);
            var stands = known ?? StandsAsThePositionHasIt(expression, receiverType, parameterType, ctx, context);
            ctx.IndexReadings.Made(expression, enclosing, stands);
            if(stands)
            {
                return (known is null
                    ? ctx.IndexReadings.AsTried(() => ExpressionBinder.BindExpression(expression, ctx, context))
                    : ExpressionBinder.BindExpression(expression, ctx, context), null);
            }
        }

        Tried? tried = null;
        if(parameterType is null)
        {
            (tried, var wantsFlags) = ctx.Flags.Withhold(() => TryEachIndexer(expression, written, receiverType, ctx, context));

            if(tried is null || (wantsFlags && FlagsBinder.MisfitsLambda(tried.Choice, [tried.Deferred], ctx, context)))
            {
                if(FlagsBinder.BindIndex(expression, index => Choose(receiverType, index, ctx, context), ctx, context) is { } flags)
                {
                    return (flags, null);
                }

                tried = wantsFlags ? TryReadingFlags(expression, written, receiverType, ctx, context) ?? tried : tried;
            }

            parameterType = tried?.Parameter;
        }

        var unchosen = parameterType is null && (ctx.TargetType is not null || ctx.TargetTypeIsFailed);
        var alone = unchosen || (parameterType is not null && HoldsSwitch(expression)) ? Trial(expression, ctx, context, targeted: false) : null;
        var positional = alone is { Type: var own } && (Indexability.IsIndex(own) || Indexability.IsRange(own));

        if(unchosen)
        {
            var indexers = Indexability.Indexers(receiverType);
            var choice = alone is null || positional || indexers.Count == 0 ? null : Indexability.Select(indexers, receiverType, alone, context);
            if(alone is null || choice is { Selected: null, Ambiguous.Count: 0 })
            {
                return (ExpressionBinder.BindExpression(expression, ctx, context), null);
            }

            parameterType = HoldsSwitch(expression) ? Indexability.WrittenAgainst(choice, interner) : null;
        }

        using(ctx.PushTargetType(positional ? null : parameterType))
        {
            return (ExpressionBinder.BindExpression(expression, ctx, context), tried);
        }
    }

    private static Tried? TryReadingFlags(
        ExpressionNode expression, ExpressionNode written, IMistType receiverType, BindingContext ctx, BuilderContext context)
    {
        if(ctx.Flags.IsWithheld)
        {
            ctx.Flags.WasWanted = true;
            return null;
        }

        return ctx.Flags.ChooseAgain(() => TryEachIndexer(expression, written, receiverType, ctx, context));
    }

    private static OverloadChoice<Indexer>? Choose(IMistType receiverType, Expression index, BindingContext ctx, BuilderContext context)
    {
        var declared = Indexability.Indexers(receiverType);
        var reachable = ReceiverAccess.Reachable(declared, indexer => indexer.Modifiers, receiverType, ctx.Scope);
        var indexers = reachable.Count == 0 ? declared : reachable;

        return indexers.Count == 0 ? null : Select(indexers, receiverType, index, ctx, context);
    }

    private static Tried? TryEachIndexer(
        ExpressionNode expression, ExpressionNode written, IMistType receiverType, BindingContext ctx, BuilderContext context)
    {
        var indexers = Indexability.Indexers(receiverType);
        if(indexers.Count == 0
            || ArgumentBinder.Deferred(written) is not { } deferred
            || taken(targeted: false)
            || (ctx.TargetType is not null && taken(targeted: true)))
        {
            return null;
        }

        var reachable = ReceiverAccess.Reachable(indexers, indexer => indexer.Modifiers, receiverType, ctx.Scope);
        if(reachable.Count > 1 && PositionArguments.IsChosenHere(reachable.Select(indexer => indexer.Modifiers)))
        {
            deferred = PositionArguments.Choose(deferred, ctx, context, tried => Select(reachable, receiverType, tried, ctx, context).Selected);
        }

        var choice = Select(reachable, receiverType, deferred, ctx, context);
        if(Indexability.WrittenAgainst(choice, context.ProgramModel.TypeInterner) is not { } parameter)
        {
            return null;
        }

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
        return InAScopeOfItsOwn(ctx, () => ctx.IndexReadings.Trying(
            () => Indexability.Select(indexers, receiverType, deferred, context, ctx), followed: false));
    }

    private static bool StandsAsThePositionHasIt(
        ExpressionNode expression, IMistType receiverType, IMistType? parameterType, BindingContext ctx, BuilderContext context)
    {
        var interner = context.ProgramModel.TypeInterner;
        var indexers = Indexability.Indexers(receiverType);

        if(indexers.Count == 0
            || Trial(expression, ctx, context, targeted: true, followed: true) is not { } targeted
            || Indexability.WrittenAgainst(Indexability.Select(indexers, receiverType, targeted, context), interner) is not { } parameter
            || !ConversionClassifier.IsImplicit(targeted.Type, parameter, interner))
        {
            return false;
        }

        if(!HoldsAPartToMore(targeted, interner))
        {
            return true;
        }

        if(parameterType is null)
        {
            return false;
        }

        using(ctx.PushTargetType(parameterType))
        {
            return Trial(expression, ctx, context, targeted: true) is null;
        }
    }

    private static bool HoldsAPartToMore(Expression index, TypeInterner interner)
    {
        return BodyWalker.DescendantsAndSelf(index).Any(part => part switch
        {
            SwitchExpression selection => selection.Arms.Any(arm => !ConversionClassifier.IsImplicit(arm.Result.Type, selection.Type, interner)),
            ArrayLiteralExpression { IsTargetTyped: true } literal =>
                literal.Elements.Any(element => !ConversionClassifier.IsImplicit(element.Type, literal.ElementType, interner)),
            LambdaExpression { Result: { } result } lambda =>
                ClosingSites.ResultTarget(lambda) is { } returned && !ConversionClassifier.IsImplicit(result.Type, returned, interner),
            _ => false,
        });
    }

    private static Expression? Trial(ExpressionNode expression, BindingContext ctx, BuilderContext context, bool targeted, bool followed = false)
    {
        return InAScopeOfItsOwn(ctx, () =>
        {
            using(ctx.PushTargetType(targeted ? ctx.TargetType : null, targeted && ctx.TargetTypeIsFailed, targeted ? ctx.TupleTargetElements : null))
            {
                Expression bound = null!;
                var trial = context.Diagnostics.Withhold(() => bound = context.ProgramModel.Discarding(
                    () => ctx.IndexReadings.Trying(() => ExpressionBinder.BindExpression(expression, ctx, context), followed)));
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

    private static bool HoldsSwitch(SyntaxNode node)
    {
        return node is SwitchExpressionSuffixPostfixSuffixNode || node.Children().Any(child => child is not null && HoldsSwitch(child));
    }
}