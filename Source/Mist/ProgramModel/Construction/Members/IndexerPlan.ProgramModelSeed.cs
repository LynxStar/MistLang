using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;

namespace Mist.ProgramModel.Construction.Members;

internal interface IIndexerFacts
{
    ITypeParameter? Slot(IMistType host);
    IMistType Storage(IMistType declared);
    OwnershipKind Mode(IMistType host);
    bool HasNoDiscipline(ITypeParameter slot);
    bool CanCopyOrAlias(IMistType host, IMistType storage);
}

internal enum IndexerAction
{
    Ignore,
    BuildGetter,
    BuildSetter,
    RejectInitAndClearSetter
}

internal enum IndexerRefusal
{
    None,
    Auto,
    Body
}

internal readonly struct IndexerStep
{
    public IndexerAction Action { get; }
    public IndexerRefusal Refusal { get; }

    public IndexerStep(IndexerAction action, IndexerRefusal refusal)
    {
        Action = action;
        Refusal = refusal;
    }
}

internal readonly struct IndexerPublication
{
    public bool Include { get; }
    public ITypeParameter? ReadCondition { get; }

    public IndexerPublication(bool include, ITypeParameter? condition)
    {
        Include = include;
        ReadCondition = condition;
    }
}

internal readonly struct IndexerPlan
{
    public bool RefuseAsync { get; }
    public bool ValidateIntrinsic { get; }
    private bool AllowAuto { get; }
    private bool IsRef { get; }

    public IndexerPlan(MemberModifiers owner, bool isAbstract)
    {
        RefuseAsync = owner.IsAsync;
        ValidateIntrinsic = owner.IsIntrinsic;
        AllowAuto = isAbstract || owner.IsIntrinsic;
        IsRef = owner.IsRef;
    }

    public static BlockIndexerBodyIndexerBodyNode? Block(IndexerDeclarationNode node)
    {
        if(node.Body is BlockIndexerBodyIndexerBodyNode block && !block.Accessors.IsDefaultOrEmpty)
        {
            return block;
        }

        return null;
    }

    public IndexerStep Decide(AccessorShape shape)
    {
        if(shape.Slot == AccessorSlot.Init)
        {
            return new IndexerStep(IndexerAction.RejectInitAndClearSetter, IndexerRefusal.None);
        }

        if(shape.Slot == AccessorSlot.Unknown)
        {
            return new IndexerStep(IndexerAction.Ignore, IndexerRefusal.None);
        }

        var refusal = IndexerRefusal.None;
        if(shape.IsAuto && !AllowAuto)
        {
            refusal = IndexerRefusal.Auto;
        }
        else if(!shape.IsAuto && ValidateIntrinsic)
        {
            refusal = IndexerRefusal.Body;
        }

        if(shape.Slot == AccessorSlot.Getter)
        {
            return new IndexerStep(IndexerAction.BuildGetter, refusal);
        }

        return new IndexerStep(IndexerAction.BuildSetter, refusal);
    }

    public static bool Empty(bool getter, bool setter)
    {
        return !getter && !setter;
    }

    public IndexerPublication Publish(bool getter, IMistType host, IMistType declared, IIndexerFacts facts)
    {
        if(getter && !IsRef && facts.Slot(host) is ITypeParameter slot)
        {
            var storage = facts.Storage(declared);
            var subject = storage;
            if(storage is IQualifiedType qualified)
            {
                subject = qualified.ReferentType;
            }

            if(Object.ReferenceEquals(subject, slot))
            {
                if(facts.Mode(host) == OwnershipKind.Owned && facts.HasNoDiscipline(slot))
                {
                    return new IndexerPublication(true, slot);
                }

                return new IndexerPublication(facts.CanCopyOrAlias(host, storage), null);
            }
        }

        return new IndexerPublication(true, null);
    }
}