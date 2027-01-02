using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Construction.Binding;

public interface IRankedApplicant : IRankedSignature
{
    int TargetCount { get; }
    int? StatedTypeArity { get; }
    bool ErasesLengths { get; }
    bool RetypesArrays { get; }
    bool ReadsEnums { get; }
    bool Targeted { get; }
    IMistType Target(int argument);
}

public interface IRankedCall
{
    int ArgumentCount { get; }
    IMistType ArgumentType(int argument);
    bool Accepts(int argument, IMistType target);
    int? CompareContextual(int argument, IMistType left, IMistType right);
    IMistType? EnumNumber(IMistType argument);
    IMistType Normalized(IMistType written);
    int CompareForms(IRankedApplicant left, IRankedApplicant right);
    bool MeetsConstraints(IRankedApplicant applicant);
    bool HasExtensionRival(IReadOnlyList<IRankedApplicant> tied);
    bool AreDistinguishable(IReadOnlyList<IRankedApplicant> tied);
    int ClosingCount(IReadOnlyList<IRankedApplicant> tied);
}

public sealed class RankedOutcome
{
    public IRankedApplicant? Winner { get; }
    public IReadOnlyList<IRankedApplicant> Tied { get; }

    public RankedOutcome(IRankedApplicant? winner, IReadOnlyList<IRankedApplicant> tied)
    {
        Winner = winner;
        Tied = tied;
    }
}

public static class OverloadRanking
{
    public static RankedOutcome RankAdmitted(IReadOnlyList<IRankedApplicant> applicants, IRankedCall call, IRankingRelations relations)
    {
        var admitted = new List<IRankedApplicant>();
        for(var i = 0; i < applicants.Count; i++)
        {
            if(AcceptsEveryTarget(applicants[i], call))
            {
                admitted.Add(applicants[i]);
            }
        }

        if(admitted.Count == 0)
        {
            return new RankedOutcome(null, admitted);
        }

        return Rank(admitted, call, relations);
    }

    public static RankedOutcome Rank(IReadOnlyList<IRankedApplicant> applicants, IRankedCall call, IRankingRelations relations)
    {
        if(applicants.Count == 1)
        {
            return Won(applicants[0]);
        }

        var tied = Maximal(applicants, call, relations);
        if(call.HasExtensionRival(tied))
        {
            var admitted = new List<IRankedApplicant>();
            foreach(var applicant in tied)
            {
                if(call.MeetsConstraints(applicant))
                {
                    admitted.Add(applicant);
                }
            }

            if(admitted.Count > 0)
            {
                tied = admitted;
            }
        }

        if(tied.Count == 1
            || (!call.AreDistinguishable(tied) && !call.HasExtensionRival(tied) && call.ClosingCount(tied) < 2))
        {
            return Won(tied[0]);
        }

        return new RankedOutcome(null, tied);
    }

    private static RankedOutcome Won(IRankedApplicant winner)
    {
        return new RankedOutcome(winner, []);
    }

    private static bool AcceptsEveryTarget(IRankedApplicant applicant, IRankedCall call)
    {
        for(var i = 0; i < applicant.TargetCount; i++)
        {
            if(!call.Accepts(i, applicant.Target(i)))
            {
                return false;
            }
        }

        return true;
    }

    private static List<IRankedApplicant> Maximal(IReadOnlyList<IRankedApplicant> applicants, IRankedCall call, IRankingRelations relations)
    {
        var maximal = new List<IRankedApplicant>();
        for(var i = 0; i < applicants.Count; i++)
        {
            var beaten = false;
            for(var j = 0; j < applicants.Count && !beaten; j++)
            {
                beaten = i != j && IsBetter(applicants[j], applicants[i], call, relations);
            }

            if(!beaten)
            {
                maximal.Add(applicants[i]);
            }
        }

        return maximal;
    }

    private static bool IsBetter(IRankedApplicant left, IRankedApplicant right, IRankedCall call, IRankingRelations relations)
    {
        var strictlyBetterSomewhere = false;
        for(var i = 0; i < call.ArgumentCount; i++)
        {
            var comparison = CompareArgument(i, left, right, call, relations);
            if(comparison > 0)
            {
                return false;
            }

            if(comparison < 0)
            {
                strictlyBetterSomewhere = true;
            }
        }

        return strictlyBetterSomewhere || BeatsOnSignature(left, right, call, relations);
    }

    private static int CompareArgument(int argument, IRankedApplicant left, IRankedApplicant right, IRankedCall call, IRankingRelations relations)
    {
        var leftTarget = left.Target(argument);
        var rightTarget = right.Target(argument);
        var comparison = CompareReadings(argument, left, right, call, relations);
        if(comparison == 0 && left.Targeted)
        {
            comparison = ConversionOrder.Targets(leftTarget, rightTarget, relations);
        }

        if(comparison == 0 && (left.ErasesLengths || right.ErasesLengths || left.RetypesArrays))
        {
            comparison = ConversionOrder.Erasures(
                call.Normalized(call.ArgumentType(argument)), call.Normalized(leftTarget), call.Normalized(rightTarget), relations);
        }

        return comparison;
    }

    private static int CompareReadings(int argument, IRankedApplicant left, IRankedApplicant right, IRankedCall call, IRankingRelations relations)
    {
        var leftTarget = left.Target(argument);
        var rightTarget = right.Target(argument);
        if(call.CompareContextual(argument, leftTarget, rightTarget) is int contextual)
        {
            return contextual;
        }

        if(left.ReadsEnums)
        {
            return CompareEnumNumbers(call.ArgumentType(argument), leftTarget, rightTarget, call, relations);
        }

        return ConversionOrder.Conversions(call.ArgumentType(argument), leftTarget, rightTarget, relations);
    }

    private static int CompareEnumNumbers(IMistType argument, IMistType left, IMistType right, IRankedCall call, IRankingRelations relations)
    {
        if(!relations.IsIdentity(argument, left) && !relations.IsIdentity(argument, right) && call.EnumNumber(argument) is IMistType number)
        {
            return ConversionOrder.Conversions(number, left, right, relations);
        }

        return ConversionOrder.Conversions(argument, left, right, relations);
    }

    private static bool BeatsOnSignature(IRankedApplicant left, IRankedApplicant right, IRankedCall call, IRankingRelations relations)
    {
        for(var i = 0; i < call.ArgumentCount; i++)
        {
            if(!relations.IsIdentity(left.Target(i), right.Target(i)))
            {
                return false;
            }
        }

        if((left.TypeParameterCount > 0) == (right.TypeParameterCount > 0))
        {
            var form = call.CompareForms(left, right);
            if(form != 0)
            {
                return form < 0;
            }
        }

        return SignatureOrder.IsMoreSpecific(left, right, call.ArgumentCount, relations)
            || SignatureOrder.PrefersFixedTypeArity(left, right, left.StatedTypeArity, call.ArgumentCount, relations);
    }
}