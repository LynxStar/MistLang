using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal interface ILambdaTargetFacts
{
    IMistType Expand(IMistType target);
    IUnionType? Union(IMistType target);
    bool Optional(IMistType target);
    IFunctionType? Shape(IMistType target);
    bool Identity(IMistType left, IMistType right);
}

internal sealed class LambdaTargets
{
    private IMistType? chosen;

    private LambdaTargets()
    {
        chosen = null;
    }

    public static bool Unresolved(IMistType? target, IMistType error)
    {
        if(ReferenceEquals(target, error))
        {
            return true;
        }

        if(target is IUnionType union)
        {
            foreach(var arm in union.Constituents)
            {
                if(Unresolved(arm, error))
                {
                    return true;
                }
            }
        }

        return false;
    }

    public static bool General(IMistType expanded, ILambdaTargetFacts facts)
    {
        return facts.Union(expanded) is not null && !facts.Optional(expanded);
    }

    public static IMistType? GeneralArm(IMistType target, ILambdaTargetFacts facts)
    {
        var expanded = facts.Expand(target);
        if(General(expanded, facts))
        {
            return Unique(expanded, facts);
        }

        return null;
    }

    public static IFunctionType? Of(IMistType target, ILambdaTargetFacts facts)
    {
        if(Unique(target, facts) is IMistType arm)
        {
            return facts.Shape(arm);
        }

        return null;
    }

    private static IMistType? Unique(IMistType target, ILambdaTargetFacts facts)
    {
        var search = new LambdaTargets();
        if(search.Find(target, facts))
        {
            return search.chosen;
        }

        return null;
    }

    private bool Find(IMistType target, ILambdaTargetFacts facts)
    {
        var expanded = facts.Expand(target);
        if(!ReferenceEquals(expanded, target))
        {
            return Find(expanded, facts);
        }

        if(facts.Union(expanded) is IUnionType union)
        {
            foreach(var arm in union.Constituents)
            {
                if(!Find(arm, facts))
                {
                    return false;
                }
            }

            return true;
        }

        if(facts.Shape(expanded) is null)
        {
            return true;
        }

        if(chosen is IMistType first)
        {
            return facts.Identity(first, expanded);
        }

        chosen = expanded;
        return true;
    }
}