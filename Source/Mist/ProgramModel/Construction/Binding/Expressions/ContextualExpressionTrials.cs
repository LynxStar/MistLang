using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

internal sealed class ContextualExpressionTrials(BindingContext ctx, BuilderContext context) : IContextualExpressionTrials
{
    private readonly Dictionary<(UnboundContextualExpression, IMistType), Outcome> outcomes = [];

    public IContextualExpressionTrials AdmittingPriorFailures => new PriorFailuresAdmitted(this);

    public bool Fits(UnboundContextualExpression expression, IMistType target)
    {
        return Try(expression, target) == Outcome.Fits;
    }

    private Outcome Try(UnboundContextualExpression expression, IMistType target)
    {
        if(!outcomes.TryGetValue((expression, target), out var outcome))
        {
            Expression bound = null!;
            var trial = context.Diagnostics.Withhold(() => bound = context.ProgramModel.Discarding(
                () => BindAgainst(expression, target, ctx, context)));
            var reports = trial.Occurrences.Any(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
            trial.Discard();
            outcome = reports ? Outcome.Refused
                : PriorFailure.Of(bound) ? Outcome.FailedEarlier
                : AcceptsConstruction(bound) && ConversionClassifier.IsImplicit(bound.Type, target, context.ProgramModel.TypeInterner) ? Outcome.Fits
                : Outcome.Refused;
            outcomes[(expression, target)] = outcome;
        }

        return outcome;
    }

    private bool AcceptsConstruction(Expression expression)
    {
        if(expression is not NewExpression { Constructor: { } constructor } creation)
        {
            return expression is not ErrorExpression;
        }

        if(!ValuePack.AcceptsCount(constructor.ParametersList, creation.Arguments.Count))
        {
            return false;
        }

        var interner = context.ProgramModel.TypeInterner;
        for(var i = 0; i < creation.Arguments.Count; i++)
        {
            var slot = ValuePack.SlotOf(constructor.ParametersList, creation.Arguments.Count, i);
            var target = creation.ParameterTypes?[slot] ?? constructor.ParametersList[slot].Type;
            var element = ValuePack.ElementOf(constructor.ParametersList[slot]) is null ? null : ParamsCollection.ElementOf(target);
            var takesWhole = element is null || creation.Arguments.Count == constructor.ParametersList.Count;

            var argument = creation.Arguments[i];
            if(!AcceptsConstruction(argument)
                || !((takesWhole && Converts(argument, target, interner)) || (element is not null && Converts(argument, element, interner))))
            {
                return false;
            }
        }

        return true;
    }

    private static bool Converts(Expression argument, IMistType target, TypeInterner interner)
    {
        return ConversionClassifier.IsImplicit(argument.Type, target, interner)
            || ConstantConversion.Fits(argument, target)
            || TupleLiteralConversion.Fits(argument, target, interner);
    }

    internal static Expression BindAgainst(
        UnboundContextualExpression expression, IMistType? target, BindingContext ctx, BuilderContext context, bool targetIsFailed = false)
    {
        using(ctx.PushTargetType(target, targetIsFailed))
        {
            return ExpressionBinder.BindExpression(expression.Syntax, ctx, context);
        }
    }

    private enum Outcome
    {
        Refused,
        FailedEarlier,
        Fits,
    }

    private sealed class PriorFailuresAdmitted(ContextualExpressionTrials trials) : IContextualExpressionTrials
    {
        public IContextualExpressionTrials AdmittingPriorFailures => this;

        public bool Fits(UnboundContextualExpression expression, IMistType target)
        {
            return trials.Try(expression, target) != Outcome.Refused;
        }
    }
}