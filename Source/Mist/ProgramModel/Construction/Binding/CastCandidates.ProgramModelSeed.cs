using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Construction.Binding;

public interface ICastCandidate
{
    ICastOperator Declared { get; }
    IMistType Parameter { get; }
    IMistType Result { get; }
}

public interface ICastSite
{
    IRankingRelations Relations { get; }
    IEnumerable<ICastCandidate> DeclaredOn(IMistType owner);
    IMistType Normalized(IMistType written);
    bool IsFree(IMistType source, IMistType target);
    bool IsImplicit(IMistType source, IMistType target);
    bool ConstantFits(IMistType source, IMistType target);
    bool IsPacked(IMistType written);
    bool IsIntegral(IMistType written);
}

public interface ICastTuple
{
    bool Accepts(IMistType parameter);
    bool AcceptsLosslessly(IMistType parameter);
    int Compare(IMistType left, IMistType right);
}

public static class CastCandidates
{
    public static List<ICastCandidate> Explicit(IMistType from, IMistType to, ICastSite site, ICastTuple? tuple)
    {
        if(site.IsFree(from, to))
        {
            return new List<ICastCandidate>();
        }

        var source = site.Normalized(from);
        var target = site.Normalized(to);
        var reaching = Reaching(source, target, site, false, false);
        if((site.IsPacked(source) && site.IsIntegral(target)) || (site.IsPacked(target) && site.IsIntegral(source)))
        {
            reaching = Accepting(source, reaching, site, null);
        }

        if(reaching.Count < 2)
        {
            return reaching;
        }

        return Ranked(source, target, Accepting(source, reaching, site, tuple), site, tuple);
    }

    public static List<ICastCandidate> Implicit(IMistType from, IMistType to, bool intrinsicOnly, ICastSite site, ICastTuple? tuple)
    {
        if(site.IsFree(from, to) || site.ConstantFits(from, to))
        {
            return new List<ICastCandidate>();
        }

        var source = site.Normalized(from);
        var target = site.Normalized(to);
        var applicable = new List<ICastCandidate>();
        foreach(var candidate in Reaching(source, target, site, true, intrinsicOnly))
        {
            if(IsLossless(source, candidate.Parameter, site) || site.ConstantFits(source, candidate.Parameter)
                || (tuple is ICastTuple literal && literal.AcceptsLosslessly(candidate.Parameter)))
            {
                applicable.Add(candidate);
            }
        }

        return Ranked(source, target, applicable, site, tuple);
    }

    public static bool ReachesAsArgument(IMistType from, IMistType parameter, ICastSite site)
    {
        if(site.IsImplicit(from, parameter) || site.ConstantFits(from, parameter))
        {
            return true;
        }

        var called = Implicit(from, parameter, false, site, null);
        return called.Count > 0;
    }

    public static bool IsLossless(IMistType from, IMistType to, ICastSite site)
    {
        return site.IsFree(from, to) || StepsLosslessly(from, from, to, site) || StepsLosslessly(to, from, to, site);
    }

    public static bool HasImplicitParameter(IMistType target, ICastSite site, Func<IMistType, bool> admits)
    {
        foreach(var candidate in site.DeclaredOn(site.Normalized(target)))
        {
            if(candidate.Declared.IsImplicit && admits(candidate.Parameter))
            {
                return true;
            }
        }

        return false;
    }

    private static bool StepsLosslessly(IMistType owner, IMistType from, IMistType to, ICastSite site)
    {
        foreach(var candidate in site.DeclaredOn(owner))
        {
            if(candidate.Declared.IsImplicit && candidate.Declared.Modifiers.IsIntrinsic
                && site.IsFree(from, candidate.Parameter) && site.IsFree(candidate.Result, to))
            {
                return true;
            }
        }

        return false;
    }

    private static List<ICastCandidate> Reaching(
        IMistType from, IMistType to, ICastSite site, bool implicitOnly, bool intrinsicOnly)
    {
        var seen = new HashSet<(ICastOperator, string, string)>();
        var reaching = new List<ICastCandidate>();
        AddReaching(from, to, site, implicitOnly, intrinsicOnly, seen, reaching);
        AddReaching(to, to, site, implicitOnly, intrinsicOnly, seen, reaching);
        return reaching;
    }

    private static void AddReaching(
        IMistType owner, IMistType to, ICastSite site, bool implicitOnly, bool intrinsicOnly,
        HashSet<(ICastOperator, string, string)> seen, List<ICastCandidate> reaching)
    {
        foreach(var candidate in site.DeclaredOn(owner))
        {
            var declared = candidate.Declared;
            if(seen.Add((declared, candidate.Parameter.FullyQualifiedName, candidate.Result.FullyQualifiedName))
                && (declared.IsImplicit || !implicitOnly) && (declared.Modifiers.IsIntrinsic || !intrinsicOnly)
                && IsLossless(candidate.Result, to, site))
            {
                reaching.Add(candidate);
            }
        }
    }

    private static List<ICastCandidate> Accepting(
        IMistType from, List<ICastCandidate> reaching, ICastSite site, ICastTuple? tuple)
    {
        var accepting = new List<ICastCandidate>();
        foreach(var candidate in reaching)
        {
            if(ReachesAsArgument(from, candidate.Parameter, site)
                || (tuple is ICastTuple literal && literal.Accepts(candidate.Parameter)))
            {
                accepting.Add(candidate);
            }
        }

        return accepting;
    }

    private static List<ICastCandidate> Ranked(
        IMistType from, IMistType to, List<ICastCandidate> applicable, ICastSite site, ICastTuple? tuple)
    {
        var candidates = new List<ICastCandidate>();
        foreach(var candidate in applicable)
        {
            if(site.Relations.IsIdentity(candidate.Result, to))
            {
                candidates.Add(candidate);
            }
        }

        if(candidates.Count == 0)
        {
            candidates = applicable;
        }

        var unbeaten = new List<ICastCandidate>();
        foreach(var candidate in candidates)
        {
            if(!IsBeaten(from, candidate, candidates, site, tuple))
            {
                unbeaten.Add(candidate);
            }
        }

        return unbeaten;
    }

    private static bool IsBeaten(
        IMistType from, ICastCandidate candidate, List<ICastCandidate> candidates, ICastSite site, ICastTuple? tuple)
    {
        foreach(var other in candidates)
        {
            if(Compare(from, other.Parameter, candidate.Parameter, site, tuple) < 0)
            {
                return true;
            }
        }

        return false;
    }

    private static int Compare(IMistType from, IMistType left, IMistType right, ICastSite site, ICastTuple? tuple)
    {
        if(tuple is ICastTuple literal)
        {
            return literal.Compare(left, right);
        }

        return ConversionOrder.Conversions(from, left, right, site.Relations);
    }
}