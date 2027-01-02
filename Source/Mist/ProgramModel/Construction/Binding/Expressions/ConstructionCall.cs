using Mist.Generated;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

internal sealed class ConstructionCall(ArgumentBinder.BoundArguments bound, BindingContext ctx, BuilderContext context) : IConstructionCall
{
    public IReadOnlyList<IFailureValue> Arguments => bound.Arguments;

    public IEqualityComparer<IMistType> Identity => ReferenceEqualityComparer.Instance;

    public IConstructorFit Fit { get; } = new ConstructorFit(context);

    public bool HasWrittenRef => bound.WrittenRef.Contains(true);

    public bool IsWrittenRef(int argument)
    {
        return bound.WrittenRef[argument];
    }

    public bool IsSpread(IFailureValue argument)
    {
        return argument is SpreadExpression;
    }

    public IConstructionChoice Choose(IReadOnlyList<IConstructor> fitting)
    {
        var candidates = Constructors(fitting);
        return new Chosen(ctx.Enums.Choose(bound.Arguments, context, () => OverloadResolution.Select(
            candidates, bound.Arguments, receiver: null, typeArguments: null, context.ProgramModel.TypeInterner,
            constructTask: context.Resolver.ConstructTask, readsEnums: !ctx.Enums.IsWithheld), selected => selected));
    }

    public IConstructionChoice Rank(IReadOnlyList<IConstructor> fitting)
    {
        return new Chosen(OverloadResolution.RankConstructors(
            Constructors(fitting), bound.Arguments, receiver: null, context.ProgramModel.TypeInterner));
    }

    public ConstructionResult? Retry(IReadOnlyList<IConstructor> candidates)
    {
        return FlagsBinder.Retry(ctx, () => ConstructionTrials.Retarget(candidates, this));
    }

    public ITargetedTrial Try(int argument, IMistType target)
    {
        return new Trial(Attempt(bound.Written[argument], target), context);
    }

    private BindingAttempt<Expression> Attempt(ExpressionNode expression, IMistType target)
    {
        return ctx.Attempt(context, (child, builder) => ImplicitConversions.At(
            ContextualExpressionTrials.BindAgainst(new UnboundContextualExpression(expression), target, child, builder),
            target, builder.ProgramModel.TypeInterner, (child.Scope, builder)), nestedScope: true);
    }

    private static List<Constructor> Constructors(IReadOnlyList<IConstructor> candidates)
    {
        return [.. candidates.Cast<Constructor>()];
    }

    internal sealed class Chosen(OverloadChoice<Constructor> choice) : IConstructionChoice
    {
        public OverloadChoice<Constructor> Choice => choice;

        public IConstructor? Selected => choice.Selected;

        public bool IsAmbiguous => choice.Ambiguous.Count > 0;
    }

    private sealed class Trial(BindingAttempt<Expression> attempt, BuilderContext context) : ITargetedTrial
    {
        public IFailureValue Bound => attempt.Bound;

        public bool HasErrors => attempt.Failed;

        public bool Proves(IMistType target)
        {
            return context.ProgramModel.TypeInterner.Describe(attempt.Bound).To(target).IsProven;
        }

        public IFailureValue Apply(bool report)
        {
            return attempt.Apply(report);
        }
    }
}