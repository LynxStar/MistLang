using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal sealed partial class UnionSpecialization
{
    public static IEnumerable<IReadOnlyList<IMistType>?> CopiesOf(Method method)
    {
        if(!Specializes(method))
        {
            yield return null;
            yield break;
        }

        foreach(var arguments in InstancesOf(method))
        {
            yield return arguments;
        }
    }

    public static string Copied(string name, IReadOnlyList<IMistType>? arguments)
    {
        return arguments is null ? IdentifierSpelling.Of(name) : Name(name, arguments);
    }

    private static ILookup<Method, Method> DispatchedTogether(ProgramModelClass model)
    {
        return SourceTypes.Of(model).OfType<ConcreteType>()
            .SelectMany(type => SlotFillers.Answers(type, method => method.TypeParametersList.Count > 0 && SlotFillers.IsDispatched(method)))
            .Where(pair => !ReferenceEquals(pair.Slot, pair.Filler))
            .Distinct()
            .SelectMany(pair => new[] { (Method: pair.Slot, Other: pair.Filler), (Method: pair.Filler, Other: pair.Slot) })
            .ToLookup(pair => pair.Method, pair => pair.Other);
    }

    private static void RequireDispatched(HashSet<Method> requiredMethods, ILookup<Method, Method> related)
    {
        foreach(var method in requiredMethods.Where(related.Contains).ToList())
        {
            requiredMethods.UnionWith(DispatchTargets(method, related));
        }
    }

    private static List<(Method Method, IReadOnlyList<IMistType> Arguments)> Calls(ProgramModelClass model, HashSet<Method> requiredMethods)
    {
        return [.. model.GenericCalls.All().Select(call => (
            call.Method.SourceDeclaration is { } source
                && (source.DeclaringBlock?.DeclarationNode is not null || requiredMethods.Contains(source))
                ? source : call.Method,
            call.TypeArguments))];
    }

    private static List<(Method Method, IReadOnlyList<IMistType> Arguments)> Dispatched(
        List<(Method Method, IReadOnlyList<IMistType> Arguments)> calls, ILookup<Method, Method> related)
    {
        return [.. calls.SelectMany(call => related.Contains(call.Method)
            ? DispatchTargets(call.Method, related).Select(method => (method, call.Arguments))
            : [call])];
    }

    private static IEnumerable<Method> DispatchTargets(Method method, ILookup<Method, Method> related)
    {
        var pending = new Stack<Method>();
        var visited = new HashSet<Method>();
        pending.Push(method);
        while(pending.TryPop(out var target))
        {
            if(!visited.Add(target))
            {
                continue;
            }

            yield return target;
            foreach(var other in related[target])
            {
                pending.Push(other);
            }
        }
    }
}