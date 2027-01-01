using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Flow;

/// <summary>
/// The parameters of a type parameter's type that some call in the program passes a task. Only their methods have a caller
/// to tell that a task was handed on.
/// </summary>
internal sealed class TaskElements(IEnumerable<SourceRoot> bodies)
{
    private readonly HashSet<Parameter> passed = [.. bodies.SelectMany(Nodes).SelectMany(Passed)];

    public bool MayBeTask(Parameter parameter)
    {
        return passed.Contains(parameter);
    }

    private static IEnumerable<object> Nodes(SourceRoot body)
    {
        var chain = body.Member is Constructor constructor ? ChainCalls.Of(constructor) : null;
        return chain is null ? BodyWalker.DescendantsAndSelf(body.Root) : BodyWalker.DescendantsAndSelf(body.Root).Append(chain);
    }

    private static IEnumerable<Parameter> Passed(object node)
    {
        var arguments = PassedTasks.ArgumentsOf(node);
        for(var i = 0; i < arguments.Count; i++)
        {
            if(PassedTasks.ReceiverOf(node, i) is (_, { Type: TypeParameter } parameter)
                && Operands.Selected(arguments[i]).Any(leaf => TaskHolders.IsTaskReference(leaf.Type)))
            {
                yield return parameter;
            }
        }
    }
}