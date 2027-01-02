using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal interface ITupleTrials
{
    ITupleLambdas? Lambdas { get; }
    bool IsUnbound(IMistType lambda);
    bool IsFailed(IMistType slot);
    bool HasLambdaShape(IMistType slot);
    bool IsContextual(IFailureValue value);
    bool IsMethodGroup(IFailureValue value);
    bool? ContextualFits(IFailureValue value, IMistType slot);
    bool GroupFits(IFailureValue group, IMistType slot);
    bool ResultAccepts(IFailureValue tuple, IMistType target);
    bool CastAccepts(IFailureValue tuple, IMistType target);
}

internal interface ITupleValueRule
{
    bool Fits(IFailureValue element, IMistType slot);
}

internal sealed class TupleArguments : ITupleElementRule
{
    private readonly ITupleFacts facts;
    private readonly ITupleTrials trials;
    private readonly ITupleValueRule? values;
    private readonly bool targetIsFailed;

    private TupleArguments(ITupleFacts facts, ITupleTrials trials, ITupleValueRule? values, bool targetIsFailed)
    {
        this.facts = facts;
        this.trials = trials;
        this.values = values;
        this.targetIsFailed = targetIsFailed;
    }

    public static bool IsDeferred(IFailureValue value, ITupleElements facts)
    {
        if(facts.IsLambda(value))
        {
            return true;
        }

        if(facts.IsTuple(value))
        {
            foreach(var element in facts.ElementsOf(value))
            {
                if(IsDeferred(element, facts))
                {
                    return true;
                }
            }

            return false;
        }

        return HasDeferredType(value.Type, facts);
    }

    public static bool HasDeferredType(IMistType written, ITupleElements facts)
    {
        if(facts.AwaitsTarget(written))
        {
            return true;
        }

        if(written is ITupleType tuple)
        {
            foreach(var element in tuple.ElementTypes)
            {
                if(HasDeferredType(element, facts))
                {
                    return true;
                }
            }
        }

        return false;
    }

    public static bool Accepts(IFailureValue tuple, IMistType target, ITupleFacts facts, ITupleTrials trials, bool targetIsFailed)
    {
        return Target(tuple, target, facts, trials, null, targetIsFailed) is not null
            || trials.ResultAccepts(tuple, target)
            || trials.CastAccepts(tuple, target);
    }

    public static IMistType? Target(
        IFailureValue tuple, IMistType parameter, ITupleFacts facts, ITupleTrials trials, ITupleValueRule? values, bool targetIsFailed)
    {
        return TupleTargets.Target(tuple, parameter, facts, new TupleArguments(facts, trials, values, targetIsFailed), trials.Lambdas);
    }

    public static bool NeedsLambdaTarget(IFailureValue lambda, IMistType? target, ITupleFacts facts, ITupleTrials trials)
    {
        return trials.IsUnbound(lambda.Type)
            || (target is IMistType slot && trials.HasLambdaShape(slot) && !facts.IsImplicit(lambda.Type, slot));
    }

    public bool? Decide(IFailureValue element, IMistType slot)
    {
        if(facts.IsTuple(element))
        {
            return DecideTuple(element, slot);
        }

        if(facts.IsLambda(element))
        {
            return DecideLambda(element, slot);
        }

        if(trials.IsContextual(element))
        {
            return trials.ContextualFits(element, slot) ?? true;
        }

        if(trials.IsMethodGroup(element))
        {
            return trials.GroupFits(element, slot);
        }

        return values?.Fits(element, slot);
    }

    private bool? DecideLambda(IFailureValue lambda, IMistType slot)
    {
        if(targetIsFailed && trials.IsFailed(slot))
        {
            return true;
        }

        var lambdas = trials.Lambdas;
        if(trials.IsUnbound(lambda.Type)
            || (lambdas is not null && NeedsLambdaTarget(lambda, slot, facts, trials)))
        {
            return lambdas?.Fits(lambda, slot) ?? trials.HasLambdaShape(slot);
        }

        return values?.Fits(lambda, slot);
    }

    private bool? DecideTuple(IFailureValue nested, IMistType slot)
    {
        if(values is ITupleValueRule rule)
        {
            return rule.Fits(nested, slot) || Target(nested, slot, facts, trials, rule, false) is not null;
        }

        if(Accepts(nested, slot, facts, trials, targetIsFailed))
        {
            return true;
        }

        if(HasDeferredType(nested.Type, facts))
        {
            return false;
        }

        return null;
    }
}