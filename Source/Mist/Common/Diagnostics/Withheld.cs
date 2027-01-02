using System.Collections.Immutable;

namespace Mist.Common.Diagnostics;

/// Holds speculative reports for commit, discard or replay under <see cref="DiagnosticOperation"/> identity;
/// similar occurrences remain distinct.
public sealed class Withheld
{
    private readonly WithheldDecision decision = new();
    private readonly DiagnosticBag parent;
    private readonly DiagnosticOwnership? ownership;

    internal Withheld(DiagnosticBag parent, ImmutableArray<Diagnostic> occurrences, DiagnosticOwnership? ownership = null)
    {
        this.parent = parent;
        this.ownership = ownership;
        Occurrences = occurrences;
    }

    public ImmutableArray<Diagnostic> Occurrences { get; }

    public bool Decided => decision.Decided;

    public void Commit()
    {
        if(!decision.TryCommit(parent.Ownership, ownership, Append))
        {
            throw new InvalidOperationException("The withheld occurrences were already committed or discarded.");
        }
    }

    private void Append()
    {
        foreach(var occurrence in Occurrences)
        {
            parent.Add(occurrence);
        }
    }

    public void Discard()
    {
        decision.Discard();
    }

    public void Replay(Diagnostic earlier)
    {
        parent.Add(earlier);
    }
}