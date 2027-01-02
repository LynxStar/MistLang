using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

internal static class IndexTarget
{
    internal sealed record Tried(Expression Deferred, OverloadChoice<Indexer> Choice, IMistType Parameter, bool ReadsFlags);

    internal static (Expression Index, Tried? Tried) Bind(ExpressionNode expression, IMistType receiverType, BindingContext ctx, BuilderContext context)
    {
        var site = new Site(expression, receiverType, ctx, context);
        IndexTrials.Bind(site);
        return site.Result;
    }

    internal static OverloadChoice<Indexer> Reselect(
        IReadOnlyList<Indexer> indexers, IMistType receiverType, Tried tried, BindingContext ctx, BuilderContext context)
    {
        var selection = new Reselection(indexers, receiverType, tried, ctx, context);
        IndexTrials.Reselect(tried.ReadsFlags, selection);
        return selection.Choice;
    }

    private sealed class Reselection(
        IReadOnlyList<Indexer> indexers, IMistType receiverType, Tried tried, BindingContext ctx, BuilderContext context) : IIndexReselection
    {
        internal OverloadChoice<Indexer> Choice { get; private set; } = null!;

        public void Withhold()
        {
            Choice = ctx.Flags.Withhold(SelectAgain).Result;
        }

        public void ReadFlags()
        {
            Choice = ctx.Flags.ChooseAgain(SelectAgain);
        }

        private OverloadChoice<Indexer> SelectAgain()
        {
            return Select(indexers, receiverType, tried.Deferred, ctx, context);
        }
    }

    private sealed class Site(ExpressionNode expression, IMistType receiverType, BindingContext ctx, BuilderContext context) : IIndexSite
    {
        private readonly ExpressionNode written = ArgumentBinder.Unparenthesized(expression);
        private Expression? deferred;
        private OverloadChoice<Indexer>? choice;
        private Tried? tried;

        internal (Expression Index, Tried? Tried) Result { get; private set; }
        private IReadOnlyList<Indexer> Declared => field ??= Indexability.Indexers(receiverType);
        public ExpressionNode Syntax => expression;
        public IndexReadings Readings => ctx.IndexReadings;
        public IMistType? Enclosing => ctx.TargetType;
        public bool TargetFailed => ctx.TargetTypeIsFailed;
        public IMistType? Sole => Indexability.SoleParameterType(receiverType, context.ProgramModel.TypeInterner);
        public bool HasIndexers => Declared.Count != 0;
        public bool IsTuple => ArgumentBinder.PrimaryOf(written) is TupleLiteralExpressionPrimaryNode;
        public bool IsLiteral => FlagsBinder.IsLiteral(expression);
        public bool FlagsTarget => FlagsBinder.Target(ctx.TargetType, context) is not null;
        public IMistType? Chosen => tried?.Parameter;
        public bool Withheld => ctx.Flags.IsWithheld;

        public void BindTuple()
        {
            using(ctx.PushTargetType(null))
            {
                Result = (ArgumentBinder.BindUnsettledTuple((TupleLiteralExpressionPrimaryNode)ArgumentBinder.PrimaryOf(written)!, ctx, context), null);
            }
        }

        public void WithoutFlagsTarget()
        {
            using(ctx.PushTargetType(null))
            {
                Result = Bind(expression, receiverType, ctx, context);
            }
        }

        public void BindEnclosing(IndexReadings? replay)
        {
            Result = (ExpressionBinder.BindExpression(expression, replay is null ? ctx : ctx.Replaying(replay), context), null);
        }

        public void BindAgainst(IMistType? parameter)
        {
            using(ctx.PushTargetType(parameter))
            {
                Result = (ExpressionBinder.BindExpression(expression, ctx, context), tried);
            }
        }

        public IIndexProbe? Trial(bool targeted)
        {
            var attempt = BindTrial(expression, ctx, context, targeted);
            return attempt.Failed || PriorFailure.Of(attempt.Bound) ? null : new Probe(attempt, this, context);
        }

        public IIndexProbe? Against(IMistType parameter)
        {
            using(ctx.PushTargetType(parameter))
            {
                return Trial(true);
            }
        }

        public bool Defer()
        {
            deferred = ArgumentBinder.Deferred(written);
            return deferred is not null;
        }

        public IMistType? SelectReachable()
        {
            choice = Select(Reachable(), receiverType, deferred!, ctx, context);
            return Indexability.WrittenAgainst(choice);
        }

        public void Keep(IMistType parameter)
        {
            tried = new Tried(deferred!, choice!, parameter, ctx.Flags.IsSecondChoice);
        }

        public bool Withhold()
        {
            return ctx.Flags.Withhold(() => IndexTrials.TryEach(this)).Wanted;
        }

        public bool MisfitsLambda()
        {
            return FlagsBinder.MisfitsLambda(tried!.Choice, [tried.Deferred], ctx, context);
        }

        public bool BindFlags()
        {
            if(FlagsBinder.BindIndex(expression, Choose, ctx, context) is not { } flags)
            {
                return false;
            }

            Result = (flags, null);
            return true;
        }

        public void RequestFlags()
        {
            ctx.Flags.WasWanted = true;
        }

        public void Retry()
        {
            _ = ctx.Flags.ChooseAgain(() => IndexTrials.TryEach(this));
        }

        private IReadOnlyList<Indexer> Reachable()
        {
            return ReceiverAccess.Reachable(Declared, indexer => indexer.Modifiers, receiverType, ctx.Scope);
        }

        private OverloadChoice<Indexer>? Choose(Expression index)
        {
            var reachable = Reachable();
            var indexers = IndexTrials.UseDeclared(reachable.Count) ? Declared : reachable;
            return indexers.Count == 0 ? null : Select(indexers, receiverType, index, ctx, context);
        }

        internal OverloadChoice<Indexer> SelectBound(Expression index)
        {
            return Indexability.Select(Declared, receiverType, index, context);
        }
    }

    private sealed class Probe(BindingAttempt<Expression> attempt, Site site, BuilderContext context) : IIndexProbe
    {
        private OverloadChoice<Indexer> Choice => field ??= site.SelectBound(attempt.Bound);
        public IndexReadings Readings => attempt.Indexes;
        public bool Selected => Choice.Selected is not null;
        public bool Ambiguous => Choice.Ambiguous.Count != 0;
        public IMistType? Parameter => Indexability.WrittenAgainst(Choice);
        public bool IsIndex => Indexability.IsIndex(attempt.Bound.Type);
        public bool IsRange => Indexability.IsRange(attempt.Bound.Type);
        public bool MissingConstructor => attempt.Bound is NewExpression { Constructor: null };
        public bool HasArguments => attempt.Bound is NewExpression { Arguments.Count: > 0 };

        public bool ConvertsTo(IMistType parameter)
        {
            return ConversionClassifier.IsImplicit(attempt.Bound.Type, parameter, context.ProgramModel.TypeInterner);
        }

        public bool HoldsPartToMore()
        {
            return BodyWalker.DescendantsAndSelf(attempt.Bound).SelectMany(ValueDestination.Of).Any(destination =>
                IndexTrials.ChecksDestination(destination.Kind == DestinationKind.SwitchArm, destination.Kind == DestinationKind.LambdaResult,
                    destination.Kind == DestinationKind.ArrayElement, destination.IsTargetTyped)
                && !ConversionClassifier.IsImplicit(destination.Value.Type, destination.Type, context.ProgramModel.TypeInterner));
        }
    }

    private static OverloadChoice<Indexer> Select(
        IReadOnlyList<Indexer> indexers, IMistType receiverType, Expression deferred, BindingContext ctx, BuilderContext context)
    {
        return ctx.Attempt(context, (child, builder) => Indexability.Select(indexers, receiverType, deferred, builder, child), nestedScope: true).Bound;
    }

    private static BindingAttempt<Expression> BindTrial(ExpressionNode expression, BindingContext ctx, BuilderContext context, bool targeted)
    {
        return ctx.Attempt(context, (child, builder) =>
        {
            using(child.PushTargetType(targeted ? ctx.TargetType : null, targeted && ctx.TargetTypeIsFailed, targeted ? ctx.TupleTargetElements : null))
            {
                return ExpressionBinder.BindExpression(expression, child, builder);
            }
        }, nestedScope: true);
    }
}