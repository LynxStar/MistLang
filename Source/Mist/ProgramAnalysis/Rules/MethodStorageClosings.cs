using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.ProgramAnalysis.Rules;

internal static class MethodStorageClosings
{
    public static IEnumerable<StorageClosing> Expand(
        IReadOnlyList<StorageClosing> types, IEnumerable<TypeArgumentClosing> methodArguments, TypeInterner interner)
    {
        var calls = methodArguments
            .Where(argument => argument is { HasAdaptedStorage: false, Parameter.DeclaringMethod.Scope: not null, Argument: not ErrorType })
            .Select(argument => new Call(argument.Parameter.DeclaringMethod!, argument.Closing, argument.Node, argument.BoundIn))
            .Distinct()
            .ToList();
        if(calls.Count == 0)
        {
            yield break;
        }

        var methods = calls.Select(call => call.Method.Scope).ToHashSet<Scope>(ReferenceEqualityComparer.Instance);
        var usesByMethod = types.ToLookup(type => Within(type.BoundIn, methods));
        var callsByMethod = calls.ToLookup(call => Within(call.BoundIn, methods));
        var path = new List<(Call Call, TypeSubstitution Closing)>();
        var storage = new ContainmentStorageProjection();

        foreach(var call in calls)
        {
            foreach(var type in visit(call, call.Closing, call.Node))
            {
                yield return type;
            }
        }

        IEnumerable<StorageClosing> visit(Call call, TypeSubstitution closing, SyntaxNode at)
        {
            if(path.Exists(previous => previous.Call == call && Repeats(previous.Closing, closing, storage)))
            {
                yield break;
            }

            path.Add((call, closing));
            foreach(var type in usesByMethod[call.Method.Scope])
            {
                var substituted = closing.Apply(type.Type, interner);
                if(!ReferenceEquals(substituted, type.Type))
                {
                    yield return type with { Type = substituted, Node = at };
                }
            }

            foreach(var next in callsByMethod[call.Method.Scope])
            {
                var forwarded = next.Closing.CloseArguments(closing, interner);
                if(!ReferenceEquals(forwarded, next.Closing))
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

    private static Scope? Within(Scope? scope, HashSet<Scope> methods)
    {
        for(var current = scope; current is not null; current = current.Parent)
        {
            if(methods.Contains(current))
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

    private sealed record Call(Method Method, TypeSubstitution Closing, SyntaxNode Node, Scope? BoundIn);
}

internal readonly record struct StorageClosing(IMistType Type, SyntaxNode Node, Scope? BoundIn);