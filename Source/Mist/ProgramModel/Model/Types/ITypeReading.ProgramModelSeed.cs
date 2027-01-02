using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;

namespace Mist.ProgramModel.Model.Types;

internal enum TypeForm
{
    Other,
    Value,
    Pack,
    Captured,
    Held,
    Refinement,
    UnknownValue,
    Unknown,
    Anonymous,
    MethodGroup,
    Declared,
}

internal enum SpellingMode
{
    Source,
    Qualified,
    Structural,
}

internal interface ITypeReading
{
    TypeForm FormOf(IMistType type);

    IMistType DomainOf(IMistType value);

    string WrittenNameOf(IMistType value);

    IReadOnlyList<IMistType> ElementsOf(IMistType pack);

    string NamespaceOf(IMistType declared);

    IMistType? ProjectionSourceOf(IMistType definition);

    OwnershipKind ProjectionModeOf(IMistType definition);

    string QualifierOf(OwnershipKind ownership);

    IReadOnlyList<ITypeParameter> TypeParametersOf(IMistType definition);

    bool IsDependent(ITypeParameter parameter);

    TypePackKind PackKindOf(ITypeParameter parameter);

    OwnershipKind? ProjectedOwnershipOf(ITypeParameter parameter);

    IMethod? DeclaringMethodOf(ITypeParameter parameter);

    IExtensionBlock? ExtensionBlockOf(ITypeParameter parameter);

    bool SpellsAsBase(IRefinedType refined);

    IReadOnlyList<ITypeParameter> ClosedParametersOf(IRefinedType refined);

    IMistType? ClosingOf(IRefinedType refined, ITypeParameter parameter);

    IMistType? DeclaringTypeOf(IMethod method);

    bool IsExtensionMethod(IMethod method);

    IMistType? ReceiverTypeOf(IExtensionBlock block);
}