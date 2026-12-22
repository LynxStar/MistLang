using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

internal static class BaseClosings
{
    /// <summary>
    /// An abstract may itself derive from such a closing, since no object is an abstract. The class or struct that
    /// implements it is where a value is owed, so the walk looks through abstracts and stops at a concrete base,
    /// which answers for its own declaration.
    /// </summary>
    public static (IMistType Closing, TypeParameter Slot)? WithoutValue(IMistType written)
    {
        return Search(written, new HashSet<IMistType>(ReferenceEqualityComparer.Instance));
    }

    private static (IMistType Closing, TypeParameter Slot)? Search(IMistType written, HashSet<IMistType> visited)
    {
        if(RefinementClosings.NoCreationValue(written) is { } slot)
        {
            return (written, slot);
        }

        if(((written as ConstructedType)?.Definition ?? written) is not AbstractType definition || !visited.Add(definition))
        {
            return null;
        }

        return definition.BaseAbstractTypes.Select(inherited => Search(inherited, visited)).FirstOrDefault(found => found is not null);
    }
}