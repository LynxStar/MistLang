using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Construction.Binding;

public enum EntryOutcome : byte
{
    Selected,
    RuledOut,
    Possible
}

public interface IUnionCandidate
{
    IMistType Constituent { get; }
    IMistType Shape { get; }
    IReadOnlyList<ITupleLeaf> Slots { get; }
}

public interface IUnionFacts
{
    bool HasRepresentation { get; }
    bool Literal { get; }
    IMistType? WrittenType { get; }
    IMistType? WrittenTarget { get; }
    IMistType? WrittenMember { get; }
    IMistType Inner(IMistType entity);
    bool Same(IMistType left, IMistType right);
    bool Free(IMistType origin, IMistType destination);
    bool Identity(IMistType origin, IMistType destination);
    bool Spelt(IMistType left, IMistType right);
    bool Proven(IMistType origin, IMistType destination);
    bool WrittenProven(IMistType destination);
}

public static class UnionSelection
{
    public static IReadOnlyList<EntryOutcome> Bind(IMistType source, IUnionType target, IReadOnlyList<IUnionCandidate> entries, IUnionFacts facts)
    {
        var written = ReferenceEquals(source, facts.WrittenType);
        if(written && facts.WrittenTarget is IMistType named && facts.WrittenMember is IMistType member
            && (ReferenceEquals(named, target) || facts.Same(named, target)))
        {
            foreach(var entry in entries)
            {
                if(ReferenceEquals(entry.Constituent, member) || facts.Same(entry.Constituent, member))
                {
                    return Choose(entries, entry);
                }
            }
        }

        if(!facts.HasRepresentation)
        {
            var unknown = new List<EntryOutcome>(entries.Count);
            for(var i = 0; i < entries.Count; i++)
            {
                unknown.Add(EntryOutcome.Possible);
            }

            return unknown;
        }

        var held = facts.Inner(source);
        var candidates = new List<IUnionCandidate>();
        foreach(var entry in entries)
        {
            if(Matches(held, entry.Shape))
            {
                candidates.Add(entry);
            }
        }

        var alike = new List<IUnionCandidate>();
        foreach(var candidate in candidates)
        {
            foreach(var other in candidates)
            {
                if(!ReferenceEquals(other.Shape, candidate.Shape) && facts.Spelt(other.Shape, candidate.Shape))
                {
                    alike.Add(candidate);
                    break;
                }
            }
        }

        if(alike.Count > 0 && Named(held, entries, alike, facts) is IUnionCandidate unique)
        {
            return Choose(entries, unique);
        }

        var reached = new List<IUnionCandidate>();
        var useWritten = written && (facts.Literal || held is not ITupleType);
        foreach(var candidate in candidates)
        {
            if(!alike.Contains(candidate) && ((useWritten && facts.WrittenProven(candidate.Shape))
                || (!useWritten && facts.Proven(source, candidate.Shape))))
            {
                reached.Add(candidate);
            }
        }

        var exact = new List<IUnionCandidate>();
        foreach(var candidate in reached)
        {
            if(facts.Spelt(held, candidate.Shape))
            {
                exact.Add(candidate);
            }
        }

        if(exact.Count == 1)
        {
            return Choose(entries, exact[0]);
        }

        var narrowest = new List<IUnionCandidate>();
        foreach(var candidate in reached)
        {
            if(Narrowest(candidate, reached, facts))
            {
                narrowest.Add(candidate);
            }
        }

        if(narrowest.Count == 1)
        {
            return Choose(entries, narrowest[0]);
        }

        return Possible(entries, reached);
    }

    private static bool Matches(IMistType held, IMistType shape)
    {
        if(held is ITupleType tuple)
        {
            return shape is ITupleType target && target.ElementTypes.Count == tuple.ElementTypes.Count;
        }

        return true;
    }

    private static IUnionCandidate? Named(IMistType held, IReadOnlyList<IUnionCandidate> entries, List<IUnionCandidate> alike, IUnionFacts facts)
    {
        var free = new List<IUnionCandidate>();
        var identical = new List<IUnionCandidate>();
        foreach(var entry in entries)
        {
            if(facts.Free(held, entry.Constituent))
            {
                free.Add(entry);
            }
        }

        foreach(var entry in free)
        {
            if(facts.Identity(held, entry.Shape))
            {
                identical.Add(entry);
            }
        }

        var named = free;
        if(identical.Count == 1)
        {
            named = identical;
        }

        if(named.Count == 1)
        {
            foreach(var entry in alike)
            {
                if(ReferenceEquals(entry.Shape, named[0].Shape))
                {
                    return named[0];
                }
            }
        }

        return null;
    }

    private static bool Narrowest(IUnionCandidate candidate, List<IUnionCandidate> reached, IUnionFacts facts)
    {
        foreach(var other in reached)
        {
            if(!facts.Proven(candidate.Shape, other.Shape))
            {
                return false;
            }
        }

        return true;
    }

    private static IReadOnlyList<EntryOutcome> Choose(IReadOnlyList<IUnionCandidate> entries, IUnionCandidate chosen)
    {
        var outcomes = new List<EntryOutcome>(entries.Count);
        foreach(var entry in entries)
        {
            if(ReferenceEquals(entry, chosen))
            {
                outcomes.Add(EntryOutcome.Selected);
            }
            else
            {
                outcomes.Add(EntryOutcome.RuledOut);
            }
        }

        return outcomes;
    }

    private static IReadOnlyList<EntryOutcome> Possible(IReadOnlyList<IUnionCandidate> entries, List<IUnionCandidate> reached)
    {
        var outcomes = new List<EntryOutcome>(entries.Count);
        foreach(var entry in entries)
        {
            if(reached.Contains(entry))
            {
                outcomes.Add(EntryOutcome.Possible);
            }
            else
            {
                outcomes.Add(EntryOutcome.RuledOut);
            }
        }

        return outcomes;
    }
}