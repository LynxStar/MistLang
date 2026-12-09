using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.ProgramModel.Model.Types;

// Qualification belongs to type identity; particular lenders and loan identities belong to value flow.
internal sealed class QualifiedType : MistType, IQualifiedType
{
    public QualifiedType(IMistType referentType, OwnershipKind ownership, bool isReadonlyRef)
        : base(NameOf(referentType.Name, ownership, isReadonlyRef),
            NameOf(referentType.FullyQualifiedName, ownership, isReadonlyRef), new Scope(null), declaringType: null)
    {
        if(!Enum.IsDefined(ownership))
        {
            throw new ArgumentOutOfRangeException(nameof(ownership));
        }

        if((isReadonlyRef && ownership != OwnershipKind.Unrestricted)
            || (!isReadonlyRef && ownership == OwnershipKind.Unrestricted))
        {
            throw new ArgumentException("A qualified type requires one ownership qualification.", nameof(ownership));
        }

        ReferentType = referentType;
        Ownership = ownership;
        IsReadonlyRef = isReadonlyRef;
    }

    public IMistType ReferentType { get; }

    public OwnershipKind Ownership { get; }

    public bool IsReadonlyRef { get; }

    public static IMistType Create(IMistType type, OwnershipKind ownership, bool isReadonlyRef = false)
    {
        if(type is ErrorType || (ownership == OwnershipKind.Unrestricted && !isReadonlyRef))
        {
            return type;
        }

        if(type is QualifiedType qualified)
        {
            return qualified.Ownership == ownership && qualified.IsReadonlyRef == isReadonlyRef
                ? qualified
                : new QualifiedType(qualified.ReferentType, ownership, isReadonlyRef);
        }

        return new QualifiedType(type, ownership, isReadonlyRef);
    }

    private static string NameOf(string referent, OwnershipKind ownership, bool isReadonlyRef)
    {
        var prefix = isReadonlyRef ? "readonly ref" : ownership.ToString().ToLowerInvariant();
        return $"{prefix} ({referent})";
    }
}