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
        IReadOnlyList<ScopedTypeUse> types, IEnumerable<MemberClosing> memberClosings, TypeInterner interner,
        IReadOnlyList<ConstructionDependency> constructionDependencies)
    {
        var calls = memberClosings.ToList();
        if(calls.Count == 0)
        {
            yield break;
        }

        var targets = calls.Select(call => call.Target).ToHashSet<Scope>(ReferenceEqualityComparer.Instance);
        var hasConstructionDependencies = constructionDependencies.Count > 0;
        var usesByMember = types.ToLookup(type => Within(type.BoundIn, targets, hasConstructionDependencies));
        var callsByMember = calls.ToLookup(call => Within(call.BoundIn, targets, hasConstructionDependencies));
        var constructionsByMember = constructionDependencies.ToLookup(construction => Within(construction.BoundIn, targets, hasConstructionDependencies));
        var path = new List<(object Edge, Scope Target, TypeSubstitution Closing)>();
        var storage = new ContainmentStorageProjection();

        foreach(var call in calls)
        {
            foreach(var type in visit(call, call.Target, call.Substitution, call.Node))
            {
                yield return type;
            }
        }

        IEnumerable<ScopedTypeUse> visit(object edge, Scope target, TypeSubstitution closing, SyntaxNode at)
        {
            if(path.Exists(previous => ReferenceEquals(previous.Edge, edge) && ReferenceEquals(previous.Target, target)
                && Repeats(previous.Closing, closing, storage)))
            {
                yield break;
            }

            path.Add((edge, target, closing));
            foreach(var type in usesByMember[target])
            {
                var substituted = closing.Apply(type.Type, interner);
                if(!ReferenceEquals(substituted, type.Type))
                {
                    yield return type with { Type = substituted, Node = at };
                }
            }

            foreach(var next in callsByMember[target])
            {
                var forwarded = next.Substitution.CloseArguments(closing, interner);
                if(!ReferenceEquals(forwarded, next.Substitution))
                {
                    foreach(var type in visit(next, next.Target, forwarded, at))
                    {
                        yield return type;
                    }
                }
            }

            foreach(var construction in constructionsByMember[target])
            {
                var product = closing.Apply(construction.Type, interner);
                var receiver = TypeSubstitution.ForReceiver(product as ConstructedType);
                if(product is ConstructedType)
                {
                    yield return new ScopedTypeUse(product, at, construction.BoundIn);
                }

                foreach(var dependency in construction.Targets(product, closing, receiver, interner))
                {
                    foreach(var type in visit(construction, dependency, receiver, at))
                    {
                        yield return type;
                    }
                }
            }

            path.RemoveAt(path.Count - 1);
        }
    }

    private static Scope? Within(Scope? scope, HashSet<Scope> targets, bool includeConstructionScopes)
    {
        for(var current = scope; current is not null; current = current.Parent)
        {
            if(targets.Contains(current) || (includeConstructionScopes && current.Parent is TypeScope { Type: ConcreteType owner }
                && ConstructionScopes.Owns(owner, current)))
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