using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.ProgramModel.Model.Types;

internal sealed class ClassType(
    string name, string namespaceName, Scope? parentScope, MistType? declaringType, TypeDeclarationNode? declarationNode)
    : ConcreteType(name, namespaceName, parentScope, declaringType, declarationNode),
    IClassType
{
    public ClassType? BorrowedProjection { get; internal set; }

    public ClassType? ProjectionSource { get; init; }

    public static (IMistType Definition, IReadOnlyList<IMistType> Arguments) Project(IMistType definition, IReadOnlyList<IMistType> arguments)
    {
        if(definition is ClassType { BorrowedProjection: { } borrowed } source
            && source.TypeParametersList.Find(parameter => parameter.ProjectedOwnership == OwnershipKind.Owned) is { } slot
            && slot.Ordinal < arguments.Count && arguments[slot.Ordinal] is IQualifiedType { Ownership: OwnershipKind.Borrowed } loan)
        {
            var referents = arguments.ToArray();
            referents[slot.Ordinal] = loan.ReferentType;
            return (borrowed, referents);
        }

        return (definition, arguments);
    }
}