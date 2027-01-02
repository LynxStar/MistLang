using System.Collections;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Construction.Resolution;

internal interface ITrialCapture
{
}

internal sealed class CaptureVisibility
{
    private readonly ITypeWalkAdapter adapter;
    private readonly HashSet<ITrialCapture> pending;
    private readonly Func<object, bool> isPending;
    private readonly Func<IMistType, bool> isListed;

    public CaptureVisibility(ITypeWalkAdapter adapter)
    {
        this.adapter = adapter;
        pending = new HashSet<ITrialCapture>();
        isPending = capture => capture is ITrialCapture made && pending.Contains(made);
        isListed = IsListed;
    }

    public TrialCaptures Root()
    {
        return new TrialCaptures(this, null);
    }

    public bool IsListed(IMistType candidate)
    {
        return pending.Count == 0 || !ParameterOccurrenceQuery.BearsCapture(candidate, adapter, isPending);
    }

    public Func<IMistType, bool>? ConditionFor(IMistType candidate)
    {
        return IsListed(candidate) ? null : isListed;
    }

    internal void Await(ITrialCapture capture)
    {
        _ = pending.Add(capture);
    }

    internal void Release(IReadOnlyList<ITrialCapture> captures)
    {
        pending.ExceptWith(captures);
    }
}

internal sealed class TrialCaptures
{
    private readonly CaptureVisibility visibility;
    private readonly IList? sink;

    internal TrialCaptures(CaptureVisibility visibility, IList? sink)
    {
        this.visibility = visibility;
        this.sink = sink;
    }

    public TrialCaptures Fork(IList sink)
    {
        return new TrialCaptures(visibility, sink);
    }

    public void Made(ITrialCapture capture)
    {
        if(sink is not null)
        {
            _ = sink.Add(capture);
            visibility.Await(capture);
        }
    }

    // Intern even the types of discarded trees. List a type only once every capture it names belongs to a retained tree.
    public void Retain(IReadOnlyList<ITrialCapture> captures)
    {
        if(sink is not null)
        {
            for(var i = 0; i < captures.Count; i++)
            {
                _ = sink.Add(captures[i]);
            }
        }
        else
        {
            visibility.Release(captures);
        }
    }
}