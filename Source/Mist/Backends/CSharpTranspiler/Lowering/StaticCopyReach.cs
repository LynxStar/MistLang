using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal sealed class StaticCopyReach : IDisposable
{
    [ThreadStatic]
    private static StaticCopyReach? current;

    private readonly HashSet<(Method Method, StructType Through)> reachable = [];

    private readonly StaticCopyReach? previous;

    private StaticCopyReach(ProgramModelClass model)
    {
        previous = current;
        var receivers = EmittedSources.Types(model).OfType<StructType>()
            .SelectMany(owner => StructFlattener.CollectAncestors(owner).Select(ancestor => (Owner: owner, Ancestor: ancestor)))
            .ToLookup(pair => pair.Ancestor.Definition);
        if(receivers.Count == 0)
        {
            return;
        }

        foreach(var root in EmittedSources.Bodies(model))
        {
            if(root.Owner is not StructType source || !receivers.Contains(source) || !IsStatic(root.Member))
            {
                continue;
            }

            foreach(var node in BodyWalker.DescendantsAndSelf(root.Root))
            {
                var (method, receiver) = node switch
                {
                    InvocationExpression { Receiver: MemberAccessExpression access, Method: var called } => (called, access.Receiver),
                    FunctionReferenceExpression group => (group.Method, group.Receiver),
                    _ => (null, null),
                };
                if(method is not { Modifiers: { IsStatic: true, Accessibility: Accessibility.Private }, DeclaringType: StructType declaring }
                    || receiver is not TypeReferenceExpression reference)
                {
                    continue;
                }

                foreach(var (owner, ancestor) in receivers[source])
                {
                    using var path = TypeEmitter.Substituting(ancestor.Path);
                    var written = BodyEmitter.Unaliased(TypeNameEmitter.Closed(reference.ReferencedType));
                    if(written is ConstructedType { Definition: StructType through }
                        && StaticHolders.MatchCopy(owner, source, declaring, written) is { Comparisons.Count: > 0 })
                    {
                        _ = reachable.Add((method, through));
                    }
                }
            }
        }
    }

    public static StaticCopyReach Enter(ProgramModelClass model)
    {
        current = new StaticCopyReach(model);
        return current;
    }

    public static MemberModifiers Modifiers(Method method, MemberType? owner)
    {
        return (owner ?? method.DeclaringType) is StructType through && current?.reachable.Contains((method, through)) == true
            ? method.Modifiers with { Accessibility = Accessibility.Internal }
            : method.Modifiers;
    }

    public void Dispose()
    {
        current = previous;
    }

    private static bool IsStatic(object? member)
    {
        return member switch
        {
            Method method => method.Modifiers.IsStatic,
            Field field => field.Modifiers.IsStatic,
            Property property => property.Modifiers.IsStatic,
            _ => false,
        };
    }
}