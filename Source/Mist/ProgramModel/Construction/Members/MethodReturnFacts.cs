using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Members;

internal sealed class MethodReturnFacts : IMethodReturnFacts
{
    public static MethodReturnFacts Instance { get; } = new();

    public ITypeParameter? DisciplineSlot(IMistType definition)
    {
        return (definition as ClassType)?.DisciplineSlot;
    }

    public IMistType? DisciplineArgument(IMistType subject)
    {
        return ClassType.DisciplineArgument(subject);
    }

    public OwnershipKind? ProjectedOwnership(IMistType subject)
    {
        return (subject as TypeParameter)?.ProjectedOwnership;
    }

    public OwnershipKind? ProjectionMode(IMistType definition)
    {
        return definition is ClassType { ProjectionSource: not null } projected ? projected.ProjectionMode : null;
    }

    public IMistType Unprojected(IMistType definition)
    {
        return ClassType.Unprojected((MistType)definition)!;
    }

    public IMistType? OptionalInner(IMistType subject)
    {
        return OptionalUnion.InnerType(subject);
    }

    public IMistType? ArrayElement(IMistType subject)
    {
        return Indexability.ArrayElement(subject);
    }

    public bool IsOwned(IMistType subject)
    {
        return OwnedDeclarations.IsOwned(subject);
    }

    public bool Same(IMistType left, IMistType right)
    {
        return TypeIdentity.Same(left, right);
    }

    public bool IsRelocation(IMemberType? owner, string name, MemberModifiers modifiers)
    {
        return BorrowedElements.IsRelocation(owner as MemberType, name, modifiers);
    }
}