using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Content;

internal readonly record struct IterationCalls(ForEachStatement Loop)
{
    public Method? Open => Loop.GetEnumerator;
    public Method? Advance => Loop.MoveNext;
    public Property? Current => Loop.Current;
    public Method? Dispose => ClrCallbacks.DisposeOf(Loop);

    public IEnumerable<object> OnEnumerator()
    {
        if(Advance is { } advance)
        {
            yield return advance;
        }

        if(Current is { } current)
        {
            yield return current;
        }

        if(Dispose is { } dispose)
        {
            yield return dispose;
        }
    }

    public IEnumerable<(object Callee, string Operation)> Calls()
    {
        if(Open is { } open)
        {
            yield return (open, "call 'GetEnumerator'");
        }

        foreach(var member in OnEnumerator())
        {
            if(member is Method method)
            {
                yield return (method, method == Advance ? "call 'MoveNext'" : "call 'Dispose'");
            }
            else if(AccessorSlot.Read(member) is { } getter)
            {
                yield return (getter, "read 'Current'");
            }
        }
    }
}