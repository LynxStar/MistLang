using System.Collections.Immutable;

namespace Mist.Lowering;

internal sealed record AnalyzedProgram(ClosedProgram Program, ImmutableHashSet<MethodKey> Waiting);

internal static class WaitAnalysis
{
    public static AnalyzedProgram Run(ClosedProgram program)
    {
        var members = program.Declarations.SelectMany(type => type.Members);
        var waiting = Propagate(members.Select(member => (member.Signature.Key, member.Body.References)));
        return new AnalyzedProgram(program, waiting);
    }

    public static ImmutableHashSet<MethodKey> Propagate(IEnumerable<(MethodKey Method, BodyReferences References)> members)
    {
        var callers = new Dictionary<MethodKey, List<MethodKey>>();
        var pending = new Queue<MethodKey>();
        foreach(var (method, references) in members)
        {
            if(references.Suspends)
            {
                pending.Enqueue(method);
            }

            foreach(var called in references.Calls)
            {
                if(!callers.TryGetValue(called, out var incoming))
                {
                    callers.Add(called, incoming = []);
                }

                incoming.Add(method);
            }
        }

        var waiting = ImmutableHashSet.CreateBuilder<MethodKey>();
        while(pending.TryDequeue(out var method))
        {
            if(waiting.Add(method) && callers.TryGetValue(method, out var incoming))
            {
                incoming.ForEach(pending.Enqueue);
            }
        }

        return waiting.ToImmutable();
    }
}