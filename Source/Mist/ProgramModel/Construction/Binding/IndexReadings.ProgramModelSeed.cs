using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal readonly struct IndexReading
{
    public ExpressionNode Index { get; }
    public IMistType Target { get; }
    public bool Stands { get; }

    public IndexReading(ExpressionNode index, IMistType target, bool stands)
    {
        Index = index;
        Target = target;
        Stands = stands;
    }
}

internal sealed class IndexReadings
{
    private readonly List<IndexReading>? made;
    private List<IndexReading>? known;
    private int cursor;

    public IndexReadings()
    {
        made = new List<IndexReading>();
    }

    public IndexReadings(bool collecting)
    {
        if(collecting)
        {
            made = new List<IndexReading>();
        }
    }

    private IndexReadings(List<IndexReading>? destination, List<IndexReading>? answers)
    {
        made = destination;
        known = answers;
    }

    public IndexReadings Replaying(IndexReadings trial)
    {
        if(trial.made is List<IndexReading> answers)
        {
            return new IndexReadings(made, answers.GetRange(0, answers.Count));
        }

        return new IndexReadings(made, null);
    }

    public IndexReadings Fork(bool replay)
    {
        var child = new IndexReadings();
        if(replay)
        {
            child.known = known;
            child.cursor = cursor;
        }

        return child;
    }

    public void Absorb(IndexReadings child, bool replay)
    {
        if(made is List<IndexReading> destination && child.made is List<IndexReading> answers)
        {
            destination.AddRange(answers);
        }

        if(replay)
        {
            known = child.known;
            cursor = child.cursor;
        }
    }

    public bool? Known(ExpressionNode index, IMistType target)
    {
        if(known is List<IndexReading> answers && cursor < answers.Count)
        {
            var next = answers[cursor];
            if(ReferenceEquals(next.Index, index) && ReferenceEquals(next.Target, target))
            {
                cursor++;
                return next.Stands;
            }
        }

        known = null;
        return null;
    }

    public void Made(ExpressionNode index, IMistType target, bool stands)
    {
        if(made is List<IndexReading> destination)
        {
            destination.Add(new IndexReading(index, target, stands));
        }
    }
}