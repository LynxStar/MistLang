using System.Runtime.CompilerServices;
using Mist.ProgramModel.Contracts.Diagnostics;

namespace Mist.Common.Diagnostics;

internal sealed class OwnerIdentity : IEqualityComparer<ReplayHandle>
{
    public static readonly OwnerIdentity Instance = new();

    public bool Equals(ReplayHandle left, ReplayHandle right)
    {
        return ReferenceEquals(left.Value, right.Value);
    }

    public int GetHashCode(ReplayHandle key)
    {
        return RuntimeHelpers.GetHashCode(key.Value);
    }
}

public interface IReplayFacts
{
    int Ordinal(object occurrence);
    object Descriptor(object occurrence);
    bool IsError(object occurrence);
}

public sealed class DiagnosticOwnership
{
    private readonly IReplayFacts facts;
    private readonly Dictionary<ReplayHandle, Dictionary<ReplayHandle, List<ReplayHandle>>> sources;
    private ReplayCursor? replay;

    public DiagnosticOwnership(IReplayFacts facts)
    {
        this.facts = facts;
        sources = new Dictionary<ReplayHandle, Dictionary<ReplayHandle, List<ReplayHandle>>>(OwnerIdentity.Instance);
    }

    private DiagnosticOwnership(DiagnosticOwnership parent, ReplayCursor cursor)
    {
        facts = parent.facts;
        sources = parent.sources;
        replay = cursor;
    }

    public DiagnosticOwnership Fork()
    {
        if(replay is ReplayCursor active)
        {
            return new DiagnosticOwnership(this, active.Fork());
        }

        return new DiagnosticOwnership(facts);
    }

    public void Absorb(DiagnosticOwnership child)
    {
        if(child.replay is ReplayCursor cursor)
        {
            if(replay is ReplayCursor active)
            {
                active.Advance(cursor);
            }

            return;
        }

        foreach(var entry in child.sources)
        {
            foreach(var bucket in entry.Value)
            {
                foreach(var occurrence in bucket.Value)
                {
                    Record(entry.Key.Value, occurrence.Value);
                }
            }
        }
    }

    public ReplayCursor Begin(IReadOnlyList<object> reports)
    {
        var admitted = new HashSet<int>();
        for(var i = 0; i < reports.Count; i++)
        {
            _ = admitted.Add(facts.Ordinal(reports[i]));
        }

        var cursor = new ReplayCursor(replay, admitted);
        replay = cursor;
        return cursor;
    }

    public void End(ReplayCursor cursor)
    {
        replay = cursor.Enclosing;
    }

    public object? Previous(object source, object key, bool clean)
    {
        var owner = new ReplayHandle(source);
        var descriptor = new ReplayHandle(key);
        if(clean && replay is ReplayCursor active && sources.ContainsKey(owner))
        {
            var findings = sources[owner];
            if(findings.ContainsKey(descriptor))
            {
                return active.Next(owner, descriptor, findings[descriptor], facts);
            }
        }

        return null;
    }

    public void Record(object source, object occurrence)
    {
        if(replay is not null || !facts.IsError(occurrence))
        {
            return;
        }

        var owner = new ReplayHandle(source);
        if(!sources.ContainsKey(owner))
        {
            sources.Add(owner, new Dictionary<ReplayHandle, List<ReplayHandle>>());
        }

        var findings = sources[owner];
        var descriptor = new ReplayHandle(facts.Descriptor(occurrence));
        if(!findings.ContainsKey(descriptor))
        {
            findings.Add(descriptor, new List<ReplayHandle>());
        }

        var occurrences = findings[descriptor];
        var ordinal = facts.Ordinal(occurrence);
        foreach(var existing in occurrences)
        {
            if(facts.Ordinal(existing.Value) == ordinal)
            {
                return;
            }
        }

        occurrences.Add(new ReplayHandle(occurrence));
    }
}

public sealed class ReplayCursor
{
    internal ReplayCursor? Enclosing { get; }
    private readonly HashSet<int> admitted;
    private readonly Dictionary<ReplayHandle, Dictionary<ReplayHandle, int>> positions;

    internal ReplayCursor(ReplayCursor? enclosing, HashSet<int> admitted)
    {
        Enclosing = enclosing;
        this.admitted = admitted;
        positions = new Dictionary<ReplayHandle, Dictionary<ReplayHandle, int>>(OwnerIdentity.Instance);
    }

    internal ReplayCursor Fork()
    {
        var cursor = new ReplayCursor(null, admitted);
        cursor.Advance(this);
        return cursor;
    }

    internal void Advance(ReplayCursor child)
    {
        foreach(var entry in child.positions)
        {
            if(!positions.ContainsKey(entry.Key))
            {
                positions.Add(entry.Key, new Dictionary<ReplayHandle, int>(entry.Value));
            }
            else
            {
                var descriptors = positions[entry.Key];
                foreach(var consumed in entry.Value)
                {
                    if(!descriptors.ContainsKey(consumed.Key) || descriptors[consumed.Key] < consumed.Value)
                    {
                        descriptors[consumed.Key] = consumed.Value;
                    }
                }
            }
        }
    }

    internal object? Next(ReplayHandle owner, ReplayHandle descriptor, List<ReplayHandle> occurrences, IReplayFacts facts)
    {
        if(!positions.ContainsKey(owner))
        {
            positions.Add(owner, new Dictionary<ReplayHandle, int>());
        }

        var descriptors = positions[owner];
        var position = 0;
        if(descriptors.ContainsKey(descriptor))
        {
            position = descriptors[descriptor];
        }

        while(position < occurrences.Count && !admitted.Contains(facts.Ordinal(occurrences[position].Value)))
        {
            position++;
        }

        descriptors[descriptor] = position + 1;
        if(position < occurrences.Count)
        {
            return occurrences[position].Value;
        }

        return null;
    }
}

public sealed class WithheldDecision
{
    public bool Decided { get; private set; }

    public bool TryCommit(DiagnosticOwnership parent, DiagnosticOwnership? child, Action append)
    {
        if(Decided)
        {
            return false;
        }

        if(child is DiagnosticOwnership trial)
        {
            parent.Absorb(trial);
        }

        append();
        Decided = true;
        return true;
    }

    public void Discard()
    {
        Decided = true;
    }
}