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
    private List<(ExpressionNode Index, IMistType Target, bool Stands)>? made;
    private List<(ExpressionNode Index, IMistType Target, bool Stands)> tried = [];
    private Queue<(ExpressionNode Index, IMistType Target, bool Stands)>? known;

    public bool? Known(ExpressionNode index, IMistType target)
    {
        if(known is not null && known.TryPeek(out var next) && ReferenceEquals(next.Index, index) && ReferenceEquals(next.Target, target))
        {
            return known.Dequeue().Stands;
        }

        known = null;
        return null;
    }

    public void Made(ExpressionNode index, IMistType target, bool stands)
    {
        made?.Add((index, target, stands));
    }

    public T Trying<T>(Func<T> trial, bool followed)
    {
        var (outerMade, outerTried, outerKnown) = (made, tried, known);
        (made, known) = ([], null);

        try
        {
            return trial();
        }
        finally
        {
            tried = followed ? made : outerTried;
            (made, known) = (outerMade, outerKnown);
        }
    }

    public (T Result, Action Keep) Attempting<T>(Func<T> attempt)
    {
        List<(ExpressionNode, IMistType, bool)> attempted = [];
        var result = Trying(() =>
        {
            var bound = attempt();
            attempted = made!;
            return bound;
        }, followed: false);

        return (result, () => made?.AddRange(attempted));
    }

    public T AsTried<T>(Func<T> binding)
    {
        var outer = known;
        known = new(tried);

        try
        {
            return binding();
        }
        finally
        {
            known = outer;
        }
    }
}