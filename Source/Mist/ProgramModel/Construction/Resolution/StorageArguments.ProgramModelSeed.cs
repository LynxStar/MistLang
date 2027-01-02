using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;

namespace Mist.ProgramModel.Construction.Resolution;

internal enum StoragePosition
{
    None,
    ArrayElement,
    ProjectedArgument,
}

internal interface IArgumentTypes
{
    IMistType Failure { get; }
    IMistType Resolve(TypeReferenceNode written);
    IMistType ResolveSingle(SingleTypeRefNode written);
}

internal interface IStorageArgumentEntities : IArgumentTypes, IProjectionStorage
{
    IMistType? OptionalInner(IMistType argument);
    bool IsSharedRelevant(ITypeParameter parameter);
    bool IsOwned(IMistType referent);
    IMistType Qualify(IMistType referent, OwnershipKind mode);
    IMistType Unite(IReadOnlyList<IMistType> alternatives);
    void RefuseBorrowed(TypeArgumentNode written);
    void RefuseOwned(QualifiedAlternativeNode written);
}

internal static class StorageArguments
{
    public static IMistType ResolvePlain(
        TypeReferenceTypeArgumentTypeArgumentNode written, StoragePosition position, IStorageArgumentEntities entities)
    {
        var argument = entities.Resolve(written.Type);
        if(position == StoragePosition.ProjectedArgument)
        {
            ProjectionStorage.Prepare(argument, entities);
        }

        if(position == StoragePosition.None && (entities.OptionalInner(argument) ?? argument) is IQualifiedType)
        {
            entities.RefuseBorrowed(written);
            return entities.Failure;
        }

        return argument;
    }

    public static IMistType Resolve(
        QualifiedTypeArgumentTypeArgumentNode written, StoragePosition position, IStorageArgumentEntities entities)
    {
        if(position == StoragePosition.None)
        {
            entities.RefuseBorrowed(written);
            return entities.Failure;
        }

        var isProjected = position == StoragePosition.ProjectedArgument;
        if(written.SingleTypeRefs.Length == 0 && written.StorageAlternatives.Length == 0)
        {
            return Qualified(written.First, isProjected, keepsOwned: isProjected, entities);
        }

        var first = Qualified(written.First, isProjected, keepsOwned: false, entities);
        var alternatives = new List<IMistType>(written.SingleTypeRefs.Length + written.StorageAlternatives.Length + 1);
        foreach(var plain in written.SingleTypeRefs)
        {
            alternatives.Add(entities.ResolveSingle(plain));
        }

        alternatives.Add(first);
        foreach(var alternative in written.StorageAlternatives)
        {
            alternatives.Add(alternative switch
            {
                QualifiedStorageStorageAlternativeNode qualified => Qualified(qualified.Qualified, isProjected, keepsOwned: false, entities),
                PlainStorageStorageAlternativeNode plain => entities.ResolveSingle(plain.Plain),
                _ => entities.Failure,
            });
        }

        return entities.Unite(alternatives);
    }

    private static IMistType Qualified(
        QualifiedAlternativeNode written, bool isProjected, bool keepsOwned, IStorageArgumentEntities entities)
    {
        var referent = entities.ResolveSingle(written.Referent);
        if(written.Qualifier is not OwnedSpecifierOwnershipSpecifierNode)
        {
            return entities.Qualify(referent, ModeOf(written.Qualifier));
        }

        if(isProjected)
        {
            ProjectionStorage.Prepare(referent, entities);
        }

        if(!SuppliesOwner(referent, entities))
        {
            entities.RefuseOwned(written);
            return entities.Failure;
        }

        return keepsOwned ? entities.Qualify(referent, OwnershipKind.Owned) : referent;
    }

    private static bool SuppliesOwner(IMistType referent, IStorageArgumentEntities entities)
    {
        return referent switch
        {
            IQualifiedType => false,
            ITypeParameter parameter => !entities.IsSharedRelevant(parameter),
            _ => entities.IsOwned(referent),
        };
    }

    private static OwnershipKind ModeOf(OwnershipSpecifierNode qualifier)
    {
        return qualifier switch
        {
            ReadonlyRefSpecifierOwnershipSpecifierNode => OwnershipKind.ReadonlyRef,
            BorrowedSpecifierOwnershipSpecifierNode => OwnershipKind.Borrowed,
            FrozenSpecifierOwnershipSpecifierNode => OwnershipKind.Frozen,
            _ => OwnershipKind.Unrestricted,
        };
    }
}