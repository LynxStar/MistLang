using Mist.ProgramModel.Contracts;

namespace Mist.ProgramModel.Model;

internal sealed class TaskCallLog
{
    private readonly HashSet<IMethod> dropping = [];
    private readonly Dictionary<IMethod, HashSet<IMethod>> callees = [];

    public IReadOnlySet<IMethod> Dropping => dropping;

    public IReadOnlyCollection<IMethod> Callers => callees.Keys;

    public void RecordDrop(IMethod? enclosing)
    {
        if(enclosing is not null)
        {
            _ = dropping.Add(enclosing);
        }
    }

    public void RecordCall(IMethod? enclosing, IMethod? callee)
    {
        if(enclosing is null || callee is null || ReferenceEquals(enclosing, callee))
        {
            return;
        }

        if(!callees.TryGetValue(enclosing, out var called))
        {
            called = [];
            callees.Add(enclosing, called);
        }

        _ = called.Add(callee);
    }

    public void Absorb(TaskCallLog attempted)
    {
        dropping.UnionWith(attempted.dropping);
        foreach(var (caller, called) in attempted.callees)
        {
            foreach(var callee in called)
            {
                RecordCall(caller, callee);
            }
        }
    }

    public IReadOnlySet<IMethod> CalleesOf(IMethod method)
    {
        return callees.TryGetValue(method, out var called) ? called : new HashSet<IMethod>();
    }
}