using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

internal sealed class ContextualExpressionTrials : IContextualExpressionTrials, IContextualTrialFacts
{
    private readonly BindingContext ctx;
    private readonly BuilderContext context;
    private readonly ContextualTrialAdmission admission;

    public ContextualExpressionTrials(BindingContext ctx, BuilderContext context)
    {
        this.ctx = ctx;
        this.context = context;
        admission = new ContextualTrialAdmission(this);
    }

    public IContextualExpressionTrials AdmittingPriorFailures => new PriorFailuresAdmitted(admission);

    public bool Fits(UnboundContextualExpression expression, IMistType target)
    {
        return admission.Fits(expression, target, false);
    }

    ContextualAttempt IContextualTrialFacts.Attempt(IFailureValue expression, IMistType target)
    {
        var trial = ctx.Attempt(context, (child, builder) => BindAgainst((UnboundContextualExpression)expression, target, child, builder));
        return new ContextualAttempt(trial.Bound, trial.Failed);
    }

    bool IContextualTrialFacts.FailedEarlier(IFailureValue value)
    {
        return PriorFailure.Of((Expression)value);
    }

    IReadOnlyList<IFailureValue>? IContextualTrialFacts.Elements(IFailureValue value)
    {
        return ArrayLiteralFacts.ElementsOf(value);
    }

    bool IContextualTrialFacts.AwaitsElements(IFailureValue expression)
    {
        return ArrayArguments.AwaitsElementType(((UnboundContextualExpression)expression).Syntax);
    }

    bool IContextualTrialFacts.SecondChoice => ctx.Flags.IsSecondChoice;

    bool IContextualTrialFacts.IsSwitch(IFailureValue value)
    {
        return value is SwitchExpression;
    }

    bool IContextualTrialFacts.HoldsForeignElement(IFailureValue value, bool secondChoice)
    {
        return FlagsBinder.HoldsForeignElement((Expression)value, secondChoice, context.ProgramModel.TypeInterner);
    }

    bool IContextualTrialFacts.IsError(IFailureValue value)
    {
        return value is ErrorExpression;
    }

    bool IContextualTrialFacts.HasConstructor(IFailureValue value)
    {
        return value is NewExpression { Constructor: not null };
    }

    int? IContextualTrialFacts.FormCount(IFailureValue value)
    {
        return ((NewExpression)value).Form?.Arguments.Count;
    }

    IReadOnlyList<IFailureValue> IContextualTrialFacts.Arguments(IFailureValue value)
    {
        return ((NewExpression)value).Arguments;
    }

    IMistType IContextualTrialFacts.Target(IFailureValue value, int index)
    {
        return ((NewExpression)value).Form!.Value.Arguments[index].Target;
    }

    bool IContextualTrialFacts.IsImplicit(IMistType source, IMistType target)
    {
        return ConversionClassifier.IsImplicit(source, target, context.ProgramModel.TypeInterner);
    }

    bool IContextualTrialFacts.ConstantFits(IFailureValue value, IMistType target)
    {
        return ConstantConversion.Fits((Expression)value, target);
    }

    bool IContextualTrialFacts.TupleFits(IFailureValue value, IMistType target)
    {
        return TupleLiteralConversion.Fits((Expression)value, target, context.ProgramModel.TypeInterner);
    }

    internal static Expression BindAgainst(
        UnboundContextualExpression expression, IMistType? target, BindingContext ctx, BuilderContext context, bool targetIsFailed = false)
    {
        using(ctx.PushTargetType(target, targetIsFailed))
        {
            return ExpressionBinder.BindExpression(expression.Syntax, ctx, context);
        }
    }

    private sealed class PriorFailuresAdmitted(ContextualTrialAdmission admission) : IContextualExpressionTrials
    {
        public IContextualExpressionTrials AdmittingPriorFailures => this;

        public bool Fits(UnboundContextualExpression expression, IMistType target)
        {
            return admission.Fits(expression, target, true);
        }
    }
}