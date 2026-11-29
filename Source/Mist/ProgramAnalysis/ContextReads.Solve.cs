using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;

namespace Mist.ProgramAnalysis;

internal sealed record ContextRead(IMistType Key, ThisTier Tier, string Through);

internal enum ReadScope
{
    Installed,
    Relayed,
    Held,
}

internal sealed record ReadSite(object Callee, IReadOnlyList<(IMistType Key, ReadScope Scope)> InForce)
{
    public bool IsValue { get; init; }

    public IReadOnlyList<IMistType> Closing { get; init; } = [];

    public ReadScope? ScopeOf(IMistType key)
    {
        foreach(var (held, scope) in InForce)
        {
            if(ContextKeys.Same(held, key))
            {
                return scope;
            }
        }

        return null;
    }
}

internal sealed record ReadFacts(IReadOnlyList<ContextRead> Clauses, IReadOnlyList<ReadSite> Sites);

internal sealed partial class ContextReads
{
    /// <summary>
    /// The least fixpoint of what every member reads (ownership-v3 20.3): its clauses, and whatever each call it makes reaches
    /// where no <c>with</c> of its own installs that key, a <c>with</c> over its own held lease excepted (20.8). Each read keeps
    /// the least tier its reads need, <c>frozen</c> or <c>borrowed</c> (20.4), and a member it is reached through, for the
    /// report (20.9). Reads only grow and tiers only rise, so repeating the pass until nothing changes ends at the least answer,
    /// cycles included.
    /// </summary>
    public static Dictionary<object, List<ContextRead>> Solve(
        IReadOnlyDictionary<object, ReadFacts> members, Func<object, IReadOnlyList<ContextRead>> outside)
    {
        var reads = new Dictionary<object, List<ContextRead>>(ReferenceEqualityComparer.Instance);
        foreach(var (member, facts) in members)
        {
            reads[member] = [.. facts.Clauses];
        }

        IReadOnlyList<ContextRead> of(object callee)
        {
            return reads.TryGetValue(callee, out var known) ? known : outside(callee);
        }

        for(var changed = true; changed;)
        {
            changed = false;
            foreach(var (member, facts) in members)
            {
                foreach(var site in facts.Sites.Where(site => !site.IsValue))
                {
                    foreach(var read in Closed(of(site.Callee), site.Callee, site.Closing).ToList())
                    {
                        if(site.ScopeOf(read.Key) != ReadScope.Installed && Merge(reads[member], read))
                        {
                            changed = true;
                        }
                    }
                }
            }
        }

        return reads;
    }

    public static IEnumerable<ContextRead> Closed(IReadOnlyList<ContextRead> reads, object callee, IReadOnlyList<IMistType> closing)
    {
        if(closing.Count == 0 || callee is not Method method)
        {
            return reads;
        }

        var bindings = (method.SourceDeclaration ?? method).ContextBindingsList;
        return reads.Select(read => bindings.FindIndex(binding => ReferenceEquals(binding.ContextType, read.Key)) is var index and >= 0 && index < closing.Count
            ? read with { Key = closing[index] } : read);
    }

    public static bool Merge(List<ContextRead> into, ContextRead read)
    {
        var index = into.FindIndex(known => ContextKeys.Same(known.Key, read.Key));
        if(index < 0)
        {
            into.Add(read);
            return true;
        }

        if(read.Tier > into[index].Tier)
        {
            into[index] = into[index] with { Tier = read.Tier, Through = read.Through };
            return true;
        }

        return false;
    }
}