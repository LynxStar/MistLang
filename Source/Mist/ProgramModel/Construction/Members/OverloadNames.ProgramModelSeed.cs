using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Construction.Members;

internal interface IOverloadNameSite
{
    string? Signature(IMethod method);
    IReadOnlyList<string> Conditions(IMethod method);
    void Name(IMethod method, string spelling);
}

internal static class OverloadNames
{
    public static void Assign(IMethod added, IReadOnlyList<IMethod> declared, IMemberType? owner, IOverloadNameSite site)
    {
        if(added.TypeParameters.Count == 0 && !IsGeneric(owner))
        {
            return;
        }

        var family = Family(added, declared, site);
        if(family.Count > 1 && Differs(added, family, site))
        {
            for(var i = 0; i < family.Count; i++)
            {
                site.Name(family[i], $"{added.Name}ʹ{i}");
            }
        }
    }

    private static bool IsGeneric(IMemberType? owner)
    {
        return owner is IMemberType container && container.TypeParameters.Count > 0;
    }

    private static List<IMethod> Family(IMethod added, IReadOnlyList<IMethod> declared, IOverloadNameSite site)
    {
        var signature = site.Signature(added);
        var family = new List<IMethod>();
        foreach(var candidate in declared)
        {
            if(candidate.Name == added.Name && Equals(site.Signature(candidate), signature))
            {
                family.Add(candidate);
            }
        }

        return family;
    }

    private static bool Differs(IMethod added, IReadOnlyList<IMethod> family, IOverloadNameSite site)
    {
        var expected = site.Conditions(added);
        foreach(var other in family)
        {
            if(!ReferenceEquals(other, added) && !Matches(site.Conditions(other), expected))
            {
                return true;
            }
        }

        return false;
    }

    private static bool Matches(IReadOnlyList<string> left, IReadOnlyList<string> right)
    {
        if(left.Count != right.Count)
        {
            return false;
        }

        for(var i = 0; i < left.Count; i++)
        {
            if(left[i] != right[i])
            {
                return false;
            }
        }

        return true;
    }
}