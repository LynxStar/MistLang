using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal static class TypeIdentity
{
    private static StructuralIdentity Identity { get; } = new(new TypeRelationFacts());

    public static bool HasQualification(IMistType type)
    {
        return Identity.HasQualification(type);
    }

    public static bool RequiresErasedQualification(IMistType source, IMistType target)
    {
        return Identity.RequiresErasedQualification(source, target);
    }

    public static bool Same(IMistType left, IMistType right)
    {
        return Identity.Same(left, right);
    }

    public static bool DiffersAtMostInTupleNames(IMistType left, IMistType right)
    {
        return Identity.DiffersAtMostInTupleNames(left, right);
    }

    public static IMistType AsItsBodyNamesIt(IMistType type)
    {
        return Identity.AsItsBodyNamesIt(type);
    }

    public static bool IsSelfClosed(ConstructedType? enclosing)
    {
        return Identity.IsSelfClosed(enclosing);
    }
}