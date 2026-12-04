using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.ProgramAnalysis.Rules;

internal static class MemberTypeClosings
{
    public static IEnumerable<ScopedTypeUse> Expand(
        IReadOnlyList<ScopedTypeUse> types, IEnumerable<MemberClosing> memberClosings, TypeInterner interner)
    {
        var calls = memberClosings.ToList();
        if(calls.Count == 0)
        {
            yield break;
        }

        var targets = calls.Select(call => call.Target).ToHashSet<Scope>(ReferenceEqualityComparer.Instance);
        var usesByMember = types.ToLookup(type => Within(type.BoundIn, targets));
        var callsByMember = calls.ToLookup(call => Within(call.BoundIn, targets));
        var path = new List<(MemberClosing Call, TypeSubstitution Closing)>();
        var storage = new ContainmentStorageProjection();

        foreach(var call in calls)
        {
            foreach(var type in visit(call, call.Substitution, call.Node))
            {
                yield return type;
            }
        }

        IEnumerable<ScopedTypeUse> visit(MemberClosing call, TypeSubstitution closing, SyntaxNode at)
        {
            if(path.Exists(previous => previous.Call == call && Repeats(previous.Closing, closing, storage)))
            {
                yield break;
            }

            path.Add((call, closing));
            foreach(var type in usesByMember[call.Target])
            {
                var substituted = closing.Apply(type.Type, interner);
                if(!ReferenceEquals(substituted, type.Type))
                {
                    yield return type with { Type = substituted, Node = at };
                }
            }

            foreach(var next in callsByMember[call.Target])
            {
                var forwarded = next.Substitution.CloseArguments(closing, interner);
                if(!ReferenceEquals(forwarded, next.Substitution))
                {
                    foreach(var type in visit(next, forwarded, at))
                    {
                        yield return type;
                    }
                }
            }

            path.RemoveAt(path.Count - 1);
        }
    }

    private static Scope? Within(Scope? scope, HashSet<Scope> targets)
    {
        for(var current = scope; current is not null; current = current.Parent)
        {
            if(targets.Contains(current))
            {
                return current;
            }
        }

        return null;
    }

    private static bool Repeats(TypeSubstitution earlier, TypeSubstitution later, ContainmentStorageProjection storage)
    {
        return earlier.Bindings.All(pair => later.Bindings.TryGetValue(pair.Key, out var argument)
            && ClosedContainment.RepeatsArgument(pair.Value, argument) && storage.Same(pair.Value, argument));
    }
}

internal readonly record struct ScopedTypeUse(IMistType Type, SyntaxNode Node, Scope? BoundIn);