namespace Mist.ProgramModel.Construction.Binding;

internal enum FlagTrial
{
    Keep,
    Notify,
    Reopen
}

internal enum FlagRead
{
    Failed,
    NotVariable,
    Value
}

internal interface IFlagCall
{
    bool Selected { get; }
    bool Ambiguous { get; }
    int Count { get; }
    bool MayCombine(int index);
    bool FlagsSlot(int index);
    bool MisfitsLambda();
    bool LambdaHasForeignElement(int index);
}

internal static class FlagTrials
{
    public static bool CanTarget(bool operand, bool failed)
    {
        return !operand && !failed;
    }

    public static bool CanIndex(bool reference, bool parameter)
    {
        return !reference || parameter;
    }

    public static FlagRead Read(bool failed, Func<bool> readWrite)
    {
        if(failed)
        {
            return FlagRead.Failed;
        }

        if(readWrite())
        {
            return FlagRead.NotVariable;
        }

        return FlagRead.Value;
    }

    public static bool Answers(IFlagCall call)
    {
        if(call.Ambiguous)
        {
            return true;
        }

        if(!call.Selected)
        {
            return false;
        }

        for(var i = 0; i < call.Count; i++)
        {
            if(call.MayCombine(i) && call.FlagsSlot(i))
            {
                return false;
            }
        }

        return true;
    }

    public static FlagTrial Choose(IFlagCall call, bool written, bool wanted, bool withheld)
    {
        if(!written || (Answers(call) && !(wanted && call.MisfitsLambda())))
        {
            return FlagTrial.Keep;
        }

        if(wanted)
        {
            return Request(withheld);
        }

        for(var i = 0; i < call.Count; i++)
        {
            if(call.MayCombine(i))
            {
                return Request(withheld);
            }
        }

        return FlagTrial.Keep;
    }

    public static FlagTrial Request(bool withheld)
    {
        if(withheld)
        {
            return FlagTrial.Notify;
        }

        return FlagTrial.Reopen;
    }

    public static FlagTrial Retry(bool selected, bool wanted, bool withheld)
    {
        if(selected || !wanted)
        {
            return FlagTrial.Keep;
        }

        return Request(withheld);
    }

    public static bool KeepSecond(bool selected, bool ambiguous)
    {
        return selected || ambiguous;
    }

    public static FlagTrial Index(bool combines, bool failed, Func<bool> answers, bool withheld)
    {
        if(!combines || (!failed && answers()))
        {
            return FlagTrial.Keep;
        }

        return Request(withheld);
    }

    public static bool AwaitsOverload(bool failed, IFailureValue bound, IFlagElementFacts facts)
    {
        return failed && FlagElements.MayCombine(bound, facts);
    }

    public static bool MisfitsLambda(IFlagCall call)
    {
        for(var i = 0; i < call.Count; i++)
        {
            if(call.LambdaHasForeignElement(i))
            {
                return true;
            }
        }

        return false;
    }

    public static bool RecoverArguments(IFlagCall first)
    {
        return !first.Selected;
    }
}