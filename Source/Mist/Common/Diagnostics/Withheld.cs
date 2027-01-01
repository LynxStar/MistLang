using System.Collections.Immutable;

namespace Mist.Common.Diagnostics;

/// Holds speculative reports for commit, discard or replay under <see cref="DiagnosticOperation"/> identity;
/// similar occurrences remain distinct.
public sealed class Withheld
{
    private readonly DiagnosticBag parent;
    private readonly DiagnosticOwnership? ownership;

    internal Withheld(DiagnosticBag parent, ImmutableArray<Diagnostic> occurrences, DiagnosticOwnership? ownership = null)
    {
        this.parent = parent;
        this.ownership = ownership;
        Occurrences = occurrences;
    }

    public ImmutableArray<Diagnostic> Occurrences { get; }

    public bool Decided { get; private set; }

    public void Commit()
    {
        if(Decided)
        {
            throw new InvalidOperationException("The withheld occurrences were already committed or discarded.");
        }

        if(ownership is not null)
        {
            parent.Absorb(ownership);
        }

        foreach(var occurrence in Occurrences)
        {
            parent.Add(occurrence);
        }

        Decided = true;
    }

    public void Discard()
    {
        Decided = true;
    }

    public void Replay(Diagnostic earlier)
    {
        parent.Add(earlier);
    }
}