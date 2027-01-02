using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;

namespace Mist.ProgramModel.Construction.Members;

internal static class TaskCombiners
{
    public static TaskCombiner Classify(IMemberType? owner, string name, MemberModifiers modifiers, int arity,
        IReadOnlyList<IParameter> parameters, IMistType returned, IMethodReturnFacts facts)
    {
        if(owner is IClassType task && arity == 0 && parameters.Count == 1 && modifiers.IsStatic && modifiers.IsIntrinsic && !modifiers.IsRef
            && IsStandardTask(task) && !parameters[0].Modifier.IsRef)
        {
            var element = task.TypeParameters[0];
            if(facts.ArrayElement(parameters[0].Type) is IMistType input
                && ReferenceEquals(Awaited(input, task), element) && Awaited(returned, task) is IMistType output)
            {
                if(name == "WhenAll" && ReferenceEquals(facts.ArrayElement(output), element))
                {
                    return TaskCombiner.All;
                }

                if(name == "WhenAny" && ReferenceEquals(output, element))
                {
                    return TaskCombiner.Any;
                }
            }
        }

        return TaskCombiner.None;
    }

    private static bool IsStandardTask(IClassType owner)
    {
        return owner.Assembly.Kind is MistAssemblyKind.Standard && owner.TypeParameters.Count == 1
            && owner.FullyQualifiedName == "Standard.Task<>";
    }

    private static IMistType? Awaited(IMistType subject, IClassType task)
    {
        if(subject is IConstructedType constructed && ReferenceEquals(constructed.Definition, task)
            && constructed.TypeArguments.Count == 1)
        {
            return constructed.TypeArguments[0];
        }

        return null;
    }
}