using System.Collections.Immutable;
using Mist.ProgramModel.Model.Members;

namespace Mist.Lowering;

internal sealed record AnalyzedProgram(ClosedProgram Program, ImmutableHashSet<Method> Waiting);

internal static class WaitAnalysis
{
    public static AnalyzedProgram Run(ClosedProgram program)
    {
        var members = program.Declarations.SelectMany(type => type.Members);
        var waiting = Propagate(members.Select(member => (member.Declaration, member.Body.References)));
        return new AnalyzedProgram(program, waiting);
    }

    public static ImmutableHashSet<Method> Propagate(IEnumerable<(Method Method, BodyReferences References)> members)
    {
        var callers = new Dictionary<Method, List<Method>>();
        var pending = new Queue<Method>();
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

        var waiting = ImmutableHashSet.CreateBuilder<Method>();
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