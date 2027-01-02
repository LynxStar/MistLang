using Mist.ProgramModel.Contracts;

namespace Mist.ProgramModel.Construction.Binding;

internal static class StatedSettlement
{
    public static void Settle(IMethod? selected, IStatedAttempts attempts)
    {
        if(selected is { } winner)
        {
            Accept(attempts.Of(winner), attempts);
        }
        else if(!attempts.SharedSpreads)
        {
            Refuse(attempts);
        }
    }

    private static void Accept(IStatedAttempt? own, IStatedAttempts attempts)
    {
        if((own ?? attempts.Shared) is { } chosen && !chosen.IsDecided)
        {
            chosen.Apply(own is not null || !attempts.SharedSpreads);
        }
    }

    private static void Refuse(IStatedAttempts attempts)
    {
        var own = attempts.All();
        foreach(var attempt in own)
        {
            if(attempt.IsSilent)
            {
                return;
            }
        }

        var failure = attempts.Shared;
        if(failure is null && own.Count > 0)
        {
            failure = own[0];
        }

        if(failure is { } reported && !reported.IsDecided)
        {
            reported.Commit();
        }
    }
}