using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Content;

internal readonly record struct IterationCalls(ForEachStatement Loop)
{
    public bool Unrecorded => ClrCallbacks.IsUnrecorded(Loop);
    public IEnumerable<Method> EscapingMethods => LoopEnumerators.CallsReachingPastTheEnumerator(Loop);
    public Property? EscapingCurrent => LoopEnumerators.CurrentReachingPastTheEnumerator(Loop);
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

    public IEnumerable<MemberRun> Start()
    {
        if(Open is { } open)
        {
            yield return new MemberRun(Loop, RunKind.Call, open, new(ReceiverKind.Explicit, Loop.Collection), []);
        }

        if(Advance is { } advance)
        {
            yield return new MemberRun(Loop, RunKind.Advance, advance, new(ReceiverKind.Enumerator, Loop), []);
        }
    }

    public MemberRun? ReadCurrent => Current is { } current
        ? new MemberRun(Loop, RunKind.Current, current, current.Modifiers.IsStatic ? default : new(ReceiverKind.Enumerator, Loop), [])
        : null;

    public MemberRun? Finish => Dispose is { } dispose
        ? new MemberRun(Loop, RunKind.Dispose, dispose, new(ReceiverKind.Enumerator, Loop), [])
        : null;

    public IEnumerable<(object Callee, RunKind Kind)> Calls()
    {
        foreach(var run in Start())
        {
            yield return (run.Member!, run.Kind);
        }

        if(ReadCurrent is { Member: Property { Getter: { } getter } } read)
        {
            yield return (getter, read.Kind);
        }

        if(Finish is { } end)
        {
            yield return (end.Member!, end.Kind);
        }
    }
}