using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.ProgramModel.Model.Types;

// Qualification belongs to type identity; particular lenders and loan identities belong to value flow.
internal sealed class QualifiedType : MistType, IQualifiedType
{
    public QualifiedType(IMistType referentType, OwnershipKind ownership)
        : base(NameOf(referentType.Name, ownership),
            NameOf(referentType.FullyQualifiedName, ownership), new Scope(null), declaringType: null)
    {
        if(!Enum.IsDefined(ownership))
        {
            throw new ArgumentOutOfRangeException(nameof(ownership));
        }

        if(ownership == OwnershipKind.Unrestricted)
        {
            throw new ArgumentException("A qualified type requires one ownership qualification.", nameof(ownership));
        }

        ReferentType = referentType;
        Ownership = ownership;
    }

    public IMistType ReferentType { get; }

    public OwnershipKind Ownership { get; }

    public bool IsReadonlyRef => Ownership == OwnershipKind.ReadonlyRef;

    public static IMistType Create(IMistType type, OwnershipKind ownership)
    {
        if(type is ErrorType || ownership == OwnershipKind.Unrestricted)
        {
            return type;
        }

        if(type is QualifiedType qualified)
        {
            return qualified.Ownership == ownership
                ? qualified
                : new QualifiedType(qualified.ReferentType, ownership);
        }

        return new QualifiedType(type, ownership);
    }

    internal static string Spelling(OwnershipKind mode)
    {
        return mode == OwnershipKind.ReadonlyRef ? "readonly ref" : mode.ToString().ToLowerInvariant();
    }

    private static string NameOf(string referent, OwnershipKind ownership)
    {
        return $"{Spelling(ownership)} ({referent})";
    }
}