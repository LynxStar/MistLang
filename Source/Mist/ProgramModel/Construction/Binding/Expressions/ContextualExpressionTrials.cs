using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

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
                : (!ArrayArguments.IsNonEmpty(bound) || AcceptsElements(expression, bound))
                    && !FlagsBinder.HoldsForeignElement(bound, ctx.Flags.IsSecondChoice || bound is SwitchExpression, context.ProgramModel.TypeInterner)
                    && AcceptsConstruction(bound) && ConversionClassifier.IsImplicit(bound.Type, target, context.ProgramModel.TypeInterner) ? Outcome.Fits
                : Outcome.Refused;
            outcomes[(expression, target)] = outcome;
        }

        return outcome;
    }

    private bool AcceptsElements(UnboundContextualExpression expression, Expression bound)
    {
        return ArrayArguments.AwaitsElementType(expression.Syntax)
            && !FlagsBinder.HoldsForeignElement(bound, inSecondChoice: true, context.ProgramModel.TypeInterner)
            && accepts(bound);

        bool accepts(Expression value)
        {
            return value is ArrayLiteralExpression literal ? literal.Elements.All(accepts) : AcceptsConstruction(value);
        }
    }

    private bool AcceptsConstruction(Expression expression)
    {
        if(expression is not NewExpression { Constructor: { } constructor } creation)
        {
            return expression is not ErrorExpression;
        }

        var interner = context.ProgramModel.TypeInterner;
        var parameters = ValuePack.Expand(constructor.ParametersList, TypeSubstitution.ForReceiver(creation.Type as ConstructedType), interner);
        if(!ValuePack.AcceptsCount(parameters, creation.Arguments.Count))
        {
            return false;
        }

        for(var i = 0; i < creation.Arguments.Count; i++)
        {
            var parameter = parameters[ValuePack.SlotOf(parameters, creation.Arguments.Count, i)];
            var target = parameter.Type;
            var element = ValuePack.ElementOf(parameter);
            var takesWhole = element is null || creation.Arguments.Count == parameters.Count;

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