using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Construction.Resolution;

internal enum BaseEntryAccess
{
    Withheld,
    Copied,
    Written
}

internal enum BaseEntryOutcome
{
    Base,
    Abstract,
    UnresolvedBase,
    Ignored,
    ClassListsStruct,
    StructListsClass,
    ConcreteAmongAbstracts,
    NotAbstract
}

internal interface IBaseListEntities
{
    BaseEntryAccess AccessOf(BaseTypeRefNode entry);
    IMistType Resolve(BaseTypeRefNode entry);
    IMistType AsCopied(IMistType resolved);
    bool IsFailed(IMistType resolved);
    void Record(BaseTypeRefNode entry, IMistType resolved, BaseEntryOutcome outcome);
}

internal sealed class BaseListClassification
{
    private readonly HashSet<IMemberType> visited;

    public BaseListClassification()
    {
        visited = [];
    }

    public void Classify(TypeDeclarationNode declaration, IMemberType owner, IBaseListEntities entities)
    {
        if(!visited.Add(owner))
        {
            return;
        }

        if(declaration is BodyTypeTypeDeclarationNode body && body.TypeBody.BaseList is BaseListNode list)
        {
            ClassifyEntry(list.First, owner, true, entities);
            foreach(var entry in list.BaseTypeRefs)
            {
                ClassifyEntry(entry, owner, false, entities);
            }
        }
    }
    private static void ClassifyEntry(BaseTypeRefNode entry, IMemberType owner, bool isFirst, IBaseListEntities entities)
    {
        var access = entities.AccessOf(entry);
        if(access == BaseEntryAccess.Withheld)
        {
            return;
        }

        var resolved = entities.Resolve(entry);
        if(access == BaseEntryAccess.Copied)
        {
            resolved = entities.AsCopied(resolved);
        }

        entities.Record(entry, resolved, Outcome(owner, isFirst, resolved, entities.IsFailed(resolved)));
    }

    public static BaseEntryOutcome Outcome(IMemberType owner, bool isFirst, IMistType resolved, bool isFailed)
    {
        var canBeBase = isFirst && owner is IConcreteType;
        if(isFailed)
        {
            if(canBeBase)
            {
                return BaseEntryOutcome.UnresolvedBase;
            }

            return BaseEntryOutcome.Ignored;
        }

        var definition = resolved;
        if(resolved is IConstructedType constructed)
        {
            definition = constructed.Definition;
        }

        if(definition is IConcreteType)
        {
            if(!canBeBase)
            {
                return BaseEntryOutcome.ConcreteAmongAbstracts;
            }

            return AsBase(owner is IClassType, definition is IClassType);
        }

        if(definition is IAbstractType)
        {
            return BaseEntryOutcome.Abstract;
        }

        return BaseEntryOutcome.NotAbstract;
    }

    private static BaseEntryOutcome AsBase(bool ownerIsClass, bool baseIsClass)
    {
        if(ownerIsClass == baseIsClass)
        {
            return BaseEntryOutcome.Base;
        }

        if(ownerIsClass)
        {
            return BaseEntryOutcome.ClassListsStruct;
        }

        return BaseEntryOutcome.StructListsClass;
    }
}