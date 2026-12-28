using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Content;

internal static class LoopEnumerators
{
    public static IEnumerable<Method> CallsReachingPastTheEnumerator(ForEachStatement loop)
    {
        var calls = new IterationCalls(loop);
        if(calls.Open is { } getEnumerator)
        {
            yield return getEnumerator;
        }

        foreach(var method in calls.OnEnumerator().OfType<Method>())
        {
            if(!WritesOnlyTheLoopsEnumerator(loop, method.Modifiers))
            {
                yield return method;
            }
        }
    }

    public static Property? CurrentReachingPastTheEnumerator(ForEachStatement loop)
    {
        return new IterationCalls(loop).Current is { } current && !WritesOnlyTheLoopsEnumerator(loop, ReadonlyInference.Declared(current.Getter, current.Modifiers))
            ? current
            : null;
    }

    private static bool WritesOnlyTheLoopsEnumerator(ForEachStatement loop, MemberModifiers called)
    {
        return called is { WritesOnlyItsInstance: true } or { IsIntrinsic: true, IsLocal: true }
            && new IterationCalls(loop).Open is { Modifiers.IsRef: false, ReturnType: var enumerator }
            && PurityJudge.DefinitionOf(enumerator) is StructType;
    }
}