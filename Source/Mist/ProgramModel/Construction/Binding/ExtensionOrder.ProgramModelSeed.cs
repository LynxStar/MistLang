using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Construction.Binding;

public interface IExtensionSite
{
    int Count { get; }
    IExtensionBlock? Block(int index);
    IMistType? Pattern(int index);
    IMistType Close(int index, IMistType pattern);
    IMistType? Instantiate(int index, IMistType pattern);
    bool Admits(int index);
    bool IsUnknown(IMistType written);
    IMistType? Unsized(IMistType written);
    bool IsWithin(IMistType source, IMistType target);
    bool IsNarrower(IMistType source, IMistType target);
    bool IsIdentity(IMistType left, IMistType right);
    bool SameParameters(int left, int right);
    bool SameConditions(int left, int right);
    bool IsUnconditional(int index);
    bool Encloses(int index);
    int FirstPosition(int index);
    bool IsFallback(int index);
}

public sealed class ExtensionOrder
{
    private readonly IExtensionSite site;

    public ExtensionOrder(IExtensionSite site)
    {
        this.site = site;
    }

    public List<int> SpecificBlocks()
    {
        return Maximal(DeclaredNarrower);
    }

    private bool DeclaredNarrower(int candidate, int incumbent)
    {
        if(!ReferenceEquals(site.Block(candidate), site.Block(incumbent))
            && site.Pattern(candidate) is IMistType mine && site.Pattern(incumbent) is IMistType theirs)
        {
            return !site.IsUnknown(mine) && (site.IsUnknown(theirs)
                || (Narrower(mine, theirs) && !Narrower(theirs, mine)));
        }

        return false;
    }

    private bool Narrower(IMistType source, IMistType target)
    {
        return site.IsNarrower(source, target)
            || (site.Unsized(source) is IMistType erased && site.IsNarrower(erased, target));
    }

    private bool Within(IMistType source, IMistType target)
    {
        return site.IsWithin(source, target)
            || (site.Unsized(source) is IMistType erased && site.IsWithin(erased, target));
    }

    public bool Beats(int candidate, int incumbent)
    {
        if(!ReferenceEquals(site.Block(candidate), site.Block(incumbent))
            && site.Pattern(candidate) is IMistType mine && site.Pattern(incumbent) is IMistType theirs)
        {
            var first = site.Close(candidate, mine);
            var second = site.Close(incumbent, theirs);
            if(!Within(first, second))
            {
                return false;
            }

            // A bare parameter closes to the actual receiver regardless of how general its declaration is.
            var narrower = mine is not ITypeParameter;
            if(Within(second, first))
            {
                narrower = IsInstance(mine, incumbent) && !IsInstance(theirs, candidate);
            }

            return narrower && site.Admits(candidate);
        }

        return false;
    }

    private bool IsInstance(IMistType pattern, int general)
    {
        return site.Instantiate(general, pattern) is IMistType receiver
            && (ReferenceEquals(receiver, pattern) || site.IsIdentity(receiver, pattern));
    }

    public bool CloseAlike(int left, int right)
    {
        if(site.Pattern(left) is IMistType mine && site.Pattern(right) is IMistType theirs)
        {
            var first = site.Close(left, mine);
            var second = site.Close(right, theirs);
            return site.IsWithin(first, second) && site.IsWithin(second, first);
        }

        return false;
    }

    public static bool InDifferentNamespaces(IExtensionBlock? left, IExtensionBlock? right)
    {
        return left is IExtensionBlock first && right is IExtensionBlock second
            && first.NamespaceName != second.NamespaceName;
    }

    public bool AreRivals(int left, int right)
    {
        return InDifferentNamespaces(site.Block(left), site.Block(right)) && CloseAlike(left, right);
    }

    public bool HasRival()
    {
        for(var i = 0; i < site.Count; i++)
        {
            for(var j = 0; j < site.Count; j++)
            {
                if(AreRivals(i, j) && site.SameParameters(i, j))
                {
                    return true;
                }
            }
        }

        return false;
    }

    public List<int> MostSpecific()
    {
        return Maximal(Beats);
    }

    private List<int> Maximal(Func<int, int, bool> defeats)
    {
        var kept = new List<int>();
        for(var i = 0; i < site.Count; i++)
        {
            var beaten = false;
            for(var j = 0; j < site.Count; j++)
            {
                if(defeats(j, i))
                {
                    beaten = true;
                    break;
                }
            }

            if(!beaten)
            {
                kept.Add(i);
            }
        }

        return kept;
    }

    private bool Outranks(int other, int method)
    {
        var closer = InDifferentNamespaces(site.Block(other), site.Block(method))
            && site.Encloses(other) && site.FirstPosition(other) < site.FirstPosition(method)
            && !Beats(method, other);
        return (closer || Beats(other, method)) && site.SameParameters(other, method)
            && (site.SameConditions(other, method) || (closer && site.IsUnconditional(other)));
    }

    public List<int> WithoutOutranked(bool fallbackOnly)
    {
        var kept = Maximal(Outranks);
        if(!fallbackOnly)
        {
            return kept;
        }

        var fallback = new List<int>();
        foreach(var index in kept)
        {
            if(site.IsFallback(index))
            {
                fallback.Add(index);
            }
        }

        return fallback;
    }

    public List<int> Properties()
    {
        var tied = MostSpecific();
        if(tied.Count < 2)
        {
            return tied;
        }

        var chosen = tied[0];
        if(!site.Encloses(chosen))
        {
            for(var i = 1; i < tied.Count; i++)
            {
                if(AreRivals(chosen, tied[i]))
                {
                    return tied;
                }
            }
        }

        tied.RemoveRange(1, tied.Count - 1);
        return tied;
    }
}