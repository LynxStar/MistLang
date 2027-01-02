using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal enum ConstructionOutcome
{
    Unchosen,
    Refused,
    Ambiguous,
    Settled
}

internal interface IConstructionChoice
{
    IConstructor? Selected { get; }
    bool IsAmbiguous { get; }
}

internal interface ITargetedTrial
{
    IFailureValue Bound { get; }
    bool HasErrors { get; }
    bool Proves(IMistType target);
    IFailureValue Apply(bool report);
}

internal interface IConstructionCall
{
    IReadOnlyList<IFailureValue> Arguments { get; }
    IEqualityComparer<IMistType> Identity { get; }
    IConstructorFit Fit { get; }
    bool HasWrittenRef { get; }
    bool IsWrittenRef(int argument);
    bool IsSpread(IFailureValue argument);
    IConstructionChoice Choose(IReadOnlyList<IConstructor> fitting);
    IConstructionChoice Rank(IReadOnlyList<IConstructor> fitting);
    ConstructionResult? Retry(IReadOnlyList<IConstructor> candidates);
    ITargetedTrial Try(int argument, IMistType target);
}

internal sealed class ConstructionResult
{
    public ConstructionOutcome Outcome { get; }
    public IReadOnlyList<IFailureValue> Arguments { get; }
    public IConstructionChoice? Choice { get; }

    public ConstructionResult(ConstructionOutcome outcome, IReadOnlyList<IFailureValue> arguments, IConstructionChoice? choice)
    {
        Outcome = outcome;
        Arguments = arguments;
        Choice = choice;
    }
}

internal static class ConstructionTrials
{
    public static ConstructionResult Decide(bool invalid, IReadOnlyList<IConstructor> offers, IConstructionCall call)
    {
        var arguments = call.Arguments;
        if(invalid)
        {
            return new ConstructionResult(ConstructionOutcome.Unchosen, arguments, null);
        }

        var candidates = ConstructorConstraintRules.OfArity(offers, arguments.Count);
        var fitting = AsWritten(candidates, call);
        if(fitting.Count > 0)
        {
            if(call.HasWrittenRef || HoldsSpreadOrFailure(call))
            {
                return new ConstructionResult(ConstructionOutcome.Unchosen, arguments, null);
            }

            return Concluded(arguments, Chosen(fitting, call));
        }

        if(!HoldsFailure(call) && call.Retry(candidates) is ConstructionResult targeted)
        {
            return targeted;
        }

        return new ConstructionResult(ConstructionOutcome.Refused, arguments, null);
    }

    public static ConstructionResult? Retarget(IReadOnlyList<IConstructor> candidates, IConstructionCall call)
    {
        var checks = new ConstructionChecks(call);
        var fitting = new List<IConstructor>();
        foreach(var candidate in candidates)
        {
            if(checks.Prove(candidate))
            {
                fitting.Add(candidate);
            }
        }

        if(fitting.Count == 0)
        {
            return null;
        }

        var choice = call.Rank(fitting);
        if(choice.Selected is IConstructor winner)
        {
            return Concluded(checks.Apply(winner), choice);
        }

        return Concluded(call.Arguments, choice);
    }

    private static List<IConstructor> AsWritten(IReadOnlyList<IConstructor> candidates, IConstructionCall call)
    {
        var fitting = new List<IConstructor>();
        foreach(var candidate in candidates)
        {
            if(FitsAsWritten(candidate, call))
            {
                fitting.Add(candidate);
            }
        }

        return fitting;
    }

    private static bool FitsAsWritten(IConstructor candidate, IConstructionCall call)
    {
        var parameters = candidate.Parameters;
        for(var i = 0; i < parameters.Count; i++)
        {
            if(!ConstructorConstraintRules.Fits(call.Arguments[i], parameters[i].Type, call.Fit))
            {
                return false;
            }
        }

        return true;
    }

    private static IConstructionChoice Chosen(IReadOnlyList<IConstructor> fitting, IConstructionCall call)
    {
        var choice = call.Choose(fitting);
        if(ArrayLiteralTrials.IsUnanswered(choice.Selected is not null, choice.IsAmbiguous))
        {
            return call.Rank(fitting);
        }

        return choice;
    }

    private static ConstructionResult Concluded(IReadOnlyList<IFailureValue> arguments, IConstructionChoice choice)
    {
        var outcome = ConstructionOutcome.Refused;
        if(choice.Selected is not null)
        {
            outcome = ConstructionOutcome.Settled;
        }
        else if(choice.IsAmbiguous)
        {
            outcome = ConstructionOutcome.Ambiguous;
        }

        return new ConstructionResult(outcome, arguments, choice);
    }

    private static bool HoldsSpreadOrFailure(IConstructionCall call)
    {
        foreach(var argument in call.Arguments)
        {
            if(call.IsSpread(argument) || call.Fit.IsFailed(argument))
            {
                return true;
            }
        }

        return false;
    }

    private static bool HoldsFailure(IConstructionCall call)
    {
        foreach(var argument in call.Arguments)
        {
            if(call.Fit.IsFailed(argument))
            {
                return true;
            }
        }

        return false;
    }
}

internal sealed class ConstructionCheck
{
    public bool IsProven { get; }
    public ITargetedTrial? Trial { get; }

    public ConstructionCheck(bool isProven, ITargetedTrial? trial)
    {
        IsProven = isProven;
        Trial = trial;
    }
}

internal sealed class ConstructionChecks
{
    private readonly IConstructionCall call;
    private readonly List<Dictionary<IMistType, ConstructionCheck>> made;

    public ConstructionChecks(IConstructionCall call)
    {
        this.call = call;
        made = new List<Dictionary<IMistType, ConstructionCheck>>(call.Arguments.Count);
        for(var i = 0; i < call.Arguments.Count; i++)
        {
            made.Add(new Dictionary<IMistType, ConstructionCheck>(call.Identity));
        }
    }

    public bool Prove(IConstructor candidate)
    {
        var parameters = candidate.Parameters;
        for(var i = 0; i < parameters.Count; i++)
        {
            if(!At(i, parameters[i].Type).IsProven)
            {
                return false;
            }
        }

        return true;
    }

    public IReadOnlyList<IFailureValue> Apply(IConstructor winner)
    {
        var parameters = winner.Parameters;
        var applied = new List<IFailureValue>(parameters.Count);
        for(var i = 0; i < parameters.Count; i++)
        {
            if(At(i, parameters[i].Type).Trial is ITargetedTrial trial)
            {
                applied.Add(trial.Apply(false));
            }
            else
            {
                applied.Add(call.Arguments[i]);
            }
        }

        return applied;
    }

    private ConstructionCheck At(int argument, IMistType target)
    {
        var known = made[argument];
        if(known.ContainsKey(target))
        {
            return known[target];
        }

        var check = Check(argument, target);
        known.Add(target, check);
        return check;
    }

    private ConstructionCheck Check(int argument, IMistType target)
    {
        var value = call.Arguments[argument];
        if(ConstructorConstraintRules.Fits(value, target, call.Fit))
        {
            return new ConstructionCheck(true, null);
        }

        if(call.IsWrittenRef(argument) || call.Fit.IsMethodGroup(value))
        {
            return new ConstructionCheck(false, null);
        }

        var trial = call.Try(argument, target);
        return new ConstructionCheck(!trial.HasErrors && !call.Fit.IsFailed(trial.Bound) && trial.Proves(target), trial);
    }
}