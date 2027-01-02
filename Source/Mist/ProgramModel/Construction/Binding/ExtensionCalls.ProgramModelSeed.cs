namespace Mist.ProgramModel.Construction.Binding;

internal interface IExtensionTrial
{
    bool Failed { get; }
    bool PriorFailed { get; }
    bool IsError { get; }
    IEnumerable<object> Calls();
    bool MissingRef(object call);
    bool StrayRef(object call);
    bool ReceiverAdmitted(object call);
    IEnumerable<object> Targets(object part);
    bool HasError(object target);
    bool Assignable(object target);
    bool HasNested(object target);
    object NestedValue(object target);
    object Apply();
}

internal interface IExtensionCallSite
{
    int WiderCount { get; }
    int ArgumentCount { get; }
    bool AcceptsCount(int candidate);
    bool HoldsSpread(int argument);
    bool? Known();
    object Bind(bool specific);
    IExtensionTrial Attempt(bool specific);
    ExtensionDecision Withhold(Func<ExtensionDecision> decide);
    bool WantsEnums { get; }
    bool EnumsWithheld { get; }
    void Made(bool specific);
}

internal sealed class ExtensionDecision
{
    public IExtensionTrial Kept { get; }
    public bool Specific { get; }
    public bool Answers { get; }

    public ExtensionDecision(IExtensionTrial kept, bool specific, bool answers)
    {
        Kept = kept;
        Specific = specific;
        Answers = answers;
    }
}

internal static class ExtensionCalls
{
    public static object Bind(IExtensionCallSite site)
    {
        if(!CanWiden(site))
        {
            return site.Bind(true);
        }

        if(site.Known() is bool known)
        {
            return site.Bind(known);
        }

        var decided = site.Withhold(() => Decide(site));
        if(site.WantsEnums && !decided.Answers && !site.EnumsWithheld)
        {
            decided = Decide(site);
        }

        site.Made(decided.Specific);
        return decided.Kept.Apply();
    }

    public static bool CanWiden(IExtensionCallSite site)
    {
        for(var i = 0; i < site.WiderCount; i++)
        {
            if(site.AcceptsCount(i))
            {
                return true;
            }
        }

        if(site.WiderCount > 0)
        {
            for(var i = 0; i < site.ArgumentCount; i++)
            {
                if(site.HoldsSpread(i))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static ExtensionDecision Decide(IExtensionCallSite site)
    {
        var first = site.Attempt(true);
        if(Answers(first))
        {
            return new ExtensionDecision(first, true, true);
        }

        var second = site.Attempt(false);
        if(Answers(second))
        {
            return new ExtensionDecision(second, false, true);
        }

        return new ExtensionDecision(first, true, false);
    }

    public static bool Answers(IExtensionTrial trial)
    {
        return !trial.Failed && !trial.PriorFailed && !trial.IsError && CallsFit(trial);
    }

    private static bool CallsFit(IExtensionTrial trial)
    {
        foreach(var call in trial.Calls())
        {
            if(trial.MissingRef(call) || trial.StrayRef(call) || !trial.ReceiverAdmitted(call) || !Holds(call, trial))
            {
                return false;
            }
        }

        return true;
    }

    private static bool Holds(object part, IExtensionTrial trial)
    {
        foreach(var target in trial.Targets(part))
        {
            if(trial.HasError(target) || !trial.Assignable(target))
            {
                return false;
            }

            if(trial.HasNested(target) && !Holds(trial.NestedValue(target), trial))
            {
                return false;
            }
        }

        return true;
    }
}