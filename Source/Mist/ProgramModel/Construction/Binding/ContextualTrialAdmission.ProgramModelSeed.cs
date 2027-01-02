using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal enum ContextualOutcome
{
    Refused,
    FailedEarlier,
    Fits
}

internal readonly struct ContextualAttempt
{
    public IFailureValue Bound { get; }
    public bool Failed { get; }

    public ContextualAttempt(IFailureValue bound, bool failed)
    {
        Bound = bound;
        Failed = failed;
    }
}

internal interface IContextualTrialFacts
{
    ContextualAttempt Attempt(IFailureValue expression, IMistType target);
    bool FailedEarlier(IFailureValue value);
    IReadOnlyList<IFailureValue>? Elements(IFailureValue value);
    bool AwaitsElements(IFailureValue expression);
    bool SecondChoice { get; }
    bool IsSwitch(IFailureValue value);
    bool HoldsForeignElement(IFailureValue value, bool secondChoice);
    bool IsError(IFailureValue value);
    bool HasConstructor(IFailureValue value);
    int? FormCount(IFailureValue value);
    IReadOnlyList<IFailureValue> Arguments(IFailureValue value);
    IMistType Target(IFailureValue value, int index);
    bool IsImplicit(IMistType source, IMistType target);
    bool ConstantFits(IFailureValue value, IMistType target);
    bool TupleFits(IFailureValue value, IMistType target);
}

internal sealed class ContextualTrialAdmission
{
    private readonly IContextualTrialFacts facts;
    private readonly Dictionary<(IFailureValue, IMistType), ContextualOutcome> outcomes;

    public ContextualTrialAdmission(IContextualTrialFacts facts)
    {
        this.facts = facts;
        outcomes = [];
    }

    public bool Fits(IFailureValue expression, IMistType target, bool admitEarlier)
    {
        var key = (expression, target);
        if(!outcomes.TryGetValue(key, out var outcome))
        {
            outcome = Classify(expression, target);
            outcomes[key] = outcome;
        }

        return outcome == ContextualOutcome.Fits || (admitEarlier && outcome == ContextualOutcome.FailedEarlier);
    }

    private ContextualOutcome Classify(IFailureValue expression, IMistType target)
    {
        var trial = facts.Attempt(expression, target);
        if(trial.Failed)
        {
            return ContextualOutcome.Refused;
        }

        var bound = trial.Bound;
        if(facts.FailedEarlier(bound))
        {
            return ContextualOutcome.FailedEarlier;
        }

        if(facts.Elements(bound) is IReadOnlyList<IFailureValue> elements && elements.Count > 0)
        {
            if(!facts.AwaitsElements(expression) || facts.HoldsForeignElement(bound, true) || !AcceptsElements(elements))
            {
                return ContextualOutcome.Refused;
            }
        }

        if(facts.HoldsForeignElement(bound, facts.SecondChoice || facts.IsSwitch(bound))
            || !AcceptsConstruction(bound) || !facts.IsImplicit(bound.Type, target))
        {
            return ContextualOutcome.Refused;
        }

        return ContextualOutcome.Fits;
    }

    private bool AcceptsElements(IReadOnlyList<IFailureValue> elements)
    {
        for(var i = 0; i < elements.Count; i++)
        {
            var value = elements[i];
            if(facts.Elements(value) is IReadOnlyList<IFailureValue> nested)
            {
                if(!AcceptsElements(nested))
                {
                    return false;
                }
            }
            else if(!AcceptsConstruction(value))
            {
                return false;
            }
        }

        return true;
    }

    private bool AcceptsConstruction(IFailureValue value)
    {
        if(facts.HasConstructor(value) && facts.FormCount(value) is int count)
        {
            var arguments = facts.Arguments(value);
            if(count != arguments.Count)
            {
                return false;
            }

            for(var i = 0; i < count; i++)
            {
                var argument = arguments[i];
                if(!AcceptsConstruction(argument) || !Converts(argument, facts.Target(value, i)))
                {
                    return false;
                }
            }

            return true;
        }

        return !facts.IsError(value);
    }

    private bool Converts(IFailureValue argument, IMistType target)
    {
        return facts.IsImplicit(argument.Type, target)
            || facts.ConstantFits(argument, target)
            || facts.TupleFits(argument, target);
    }
}