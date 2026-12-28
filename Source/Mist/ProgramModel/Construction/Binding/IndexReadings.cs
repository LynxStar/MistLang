using System.Collections.Immutable;
using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Construction.Binding;

/// <summary>
/// Whether each index met by the binding now running stands as its position has it written, in the order they
/// were met. An index is tried before it is bound, and every index inside it is met by both, so the binding that
/// follows a trial takes the trial's answers instead of trying each of them again: without that an index nested
/// n deep is tried 2^n times. An answer is taken only for the same index against the same target, and the first
/// one that is not ends the taking.
/// </summary>
internal sealed class IndexReadings
{
    private readonly List<Reading>? made;
    private ImmutableQueue<Reading> known = ImmutableQueue<Reading>.Empty;

    private readonly record struct Reading(ExpressionNode Index, IMistType Target, bool Stands);

    public IndexReadings(bool collecting = true)
    {
        made = collecting ? [] : null;
    }

    private IndexReadings(List<Reading>? made, ImmutableQueue<Reading> known)
    {
        this.made = made;
        this.known = known;
    }

    internal IndexReadings Replaying(IndexReadings trial)
    {
        return new IndexReadings(made, ImmutableQueue.CreateRange(trial.made!));
    }

    internal IndexReadings Fork(bool replay)
    {
        return replay ? new IndexReadings([], known) : new IndexReadings();
    }

    internal void Absorb(IndexReadings child, bool replay)
    {
        made?.AddRange(child.made!);
        if(replay)
        {
            known = child.known;
        }
    }

    public bool? Known(ExpressionNode index, IMistType target)
    {
        if(!known.IsEmpty && known.Peek() is var next && ReferenceEquals(next.Index, index) && ReferenceEquals(next.Target, target))
        {
            known = known.Dequeue();
            return next.Stands;
        }

        known = ImmutableQueue<Reading>.Empty;
        return null;
    }

    public void Made(ExpressionNode index, IMistType target, bool stands)
    {
        made?.Add(new Reading(index, target, stands));
    }
}