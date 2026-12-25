using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

internal static class LoopEnumerators
{
    public static IEnumerable<Method> CallsReachingPastTheEnumerator(ForEachStatement loop)
    {
        if(loop.GetEnumerator is { } getEnumerator)
        {
            yield return getEnumerator;
        }

        foreach(var method in new[] { loop.MoveNext, ClrCallbacks.DisposeOf(loop) })
        {
            if(method is not null && !WritesOnlyTheLoopsEnumerator(loop, method.Modifiers))
            {
                yield return method;
            }
        }
    }

    public static Property? CurrentReachingPastTheEnumerator(ForEachStatement loop)
    {
        return loop.Current is { } current && !WritesOnlyTheLoopsEnumerator(loop, ReadonlyInference.Declared(current.Getter, current.Modifiers))
            ? current
            : null;
    }

    private static bool WritesOnlyTheLoopsEnumerator(ForEachStatement loop, MemberModifiers called)
    {
        return called is { WritesOnlyItsInstance: true } or { IsIntrinsic: true, IsLocal: true }
            && loop.GetEnumerator is { Modifiers.IsRef: false, ReturnType: var enumerator }
            && PurityJudge.DefinitionOf(enumerator) is StructType;
    }
}