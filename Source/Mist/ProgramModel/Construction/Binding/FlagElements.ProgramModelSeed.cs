using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal interface IFlagElementFacts
{
    bool IsArraySyntax(IFailureValue part);
    bool IsEmpty(IFailureValue part);
    int ArmCount(IFailureValue part);
    IFailureValue Arm(IFailureValue part, int index);
    int ElementCount(IFailureValue part);
    IFailureValue Element(IFailureValue part, int index);
    IEnumType? FlagsOf(IFailureValue part);
    bool IsFlagsLiteral(IFailureValue part);
    IMistType? ArrayElement(IFailureValue part);
    bool IsSwitch(IFailureValue part);
    bool Implicit(IFailureValue element, IMistType slot);
    bool Constant(IFailureValue element, IMistType slot);
    bool Tuple(IFailureValue element, IMistType slot);
}

internal sealed class FlagElements
{
    private IEnumType? shared;

    private FlagElements()
    {
    }

    public static bool MayCombine(IFailureValue part, IFlagElementFacts facts)
    {
        return IsLiteral(part, facts) && new FlagElements().Combines(part, facts);
    }

    private static bool IsLiteral(IFailureValue part, IFlagElementFacts facts)
    {
        if(facts.IsArraySyntax(part))
        {
            return true;
        }

        var count = facts.ArmCount(part);
        for(var i = 0; i < count; i++)
        {
            if(!IsLiteral(facts.Arm(part, i), facts))
            {
                return false;
            }
        }

        return count > 0;
    }

    private bool Combines(IFailureValue part, IFlagElementFacts facts)
    {
        var arms = facts.ArmCount(part);
        if(arms >= 0)
        {
            for(var i = 0; i < arms; i++)
            {
                if(!Combines(facts.Arm(part, i), facts))
                {
                    return false;
                }
            }

            return true;
        }

        if(facts.IsArraySyntax(part))
        {
            if(facts.IsEmpty(part))
            {
                return true;
            }

            var count = facts.ElementCount(part);
            for(var i = 0; i < count; i++)
            {
                if(!Combines(facts.Element(part, i), facts))
                {
                    return false;
                }
            }

            return count > 0;
        }

        if(facts.FlagsOf(part) is IEnumType flags)
        {
            shared ??= flags;
            return ReferenceEquals(shared, flags);
        }

        return false;
    }

    public static bool Foreign(IFailureValue part, bool second, IFlagElementFacts facts)
    {
        if(facts.IsFlagsLiteral(part))
        {
            return ForeignElement(part, part.Type, facts);
        }

        if(second && facts.ArrayElement(part) is IMistType slot)
        {
            return ForeignElement(part, slot, facts);
        }

        if(second && facts.IsSwitch(part))
        {
            for(var i = 0; i < facts.ArmCount(part); i++)
            {
                if(Misfits(facts.Arm(part, i), part.Type, facts))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool ForeignElement(IFailureValue part, IMistType slot, IFlagElementFacts facts)
    {
        for(var i = 0; i < facts.ElementCount(part); i++)
        {
            if(Misfits(facts.Element(part, i), slot, facts))
            {
                return true;
            }
        }

        return false;
    }

    private static bool Misfits(IFailureValue element, IMistType slot, IFlagElementFacts facts)
    {
        return !facts.Implicit(element, slot) && !facts.Constant(element, slot) && !facts.Tuple(element, slot);
    }
}