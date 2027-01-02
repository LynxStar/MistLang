using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Construction.Binding.StorageWrites;

internal interface IStorageEffect
{
    void Mention(IMistType stored);
    void ReachProperty(IProperty property, bool isStore, IClosingSubstitution closing);
    void ReachIndexer(IIndexer indexer, bool isStore, IClosingSubstitution closing);
}

internal interface IStorageClosings
{
    IEqualityComparer<IProperty> PropertyIdentity { get; }
    IClosingSubstitution Empty { get; }

    IMistType Unwrap(IMistType written);
    IMistType NonVoidPortion(IMistType written);
    bool IsDeclaredByType(IProperty property);
    IMemberType? DeclaringType(IIndexer indexer);
    IEnumerable<IExtensionBlock> Blocks();
    IMistType? ReceiverShape(IExtensionBlock block);
    IReadOnlyList<IMistType>? Unify(IExtensionBlock block, IMistType declared, IMistType receiver);
    IClosingSubstitution ForParameters(IExtensionBlock block, IReadOnlyList<IMistType> arguments);
    IClosingSubstitution ForPath(IConstructedType? receiver, IReadOnlyList<IConstructedType> path);
    IClosingSubstitution? Inherited(IMistType receiver, IMemberType declaring);
}

internal sealed class StorageAccesses(IStorageClosings closings, IStorageNodes nodes)
{
    private Dictionary<IProperty, IExtensionBlock>? blocks;

    public IReadOnlyList<IMistType> NoTypes { get; } = [];

    public static void Foreign(IReadOnlyList<IMistType> arguments, IStorageEffect effect)
    {
        for(var index = 0; index < arguments.Count; index++)
        {
            effect.Mention(arguments[index]);
        }
    }

    public void Accessor(
        IProperty property, bool isStore, IConstructedType? receiver, IReadOnlyList<IConstructedType> path,
        IReadOnlyList<IMistType> foreign, IStorageEffect effect)
    {
        if(closings.IsDeclaredByType(property))
        {
            effect.ReachProperty(property, isStore, closings.ForPath(receiver, path));
            return;
        }

        Foreign(foreign, effect);
    }

    public void Member(IIndexer indexer, bool isStore, IMistType receiver, IReadOnlyList<IMistType> foreign, IStorageEffect effect)
    {
        if(closings.DeclaringType(indexer) is IMemberType declaring
            && closings.Inherited(receiver, declaring) is IClosingSubstitution closing)
        {
            effect.ReachIndexer(indexer, isStore, closing);
            return;
        }

        Foreign(foreign, effect);
    }

    public void ExtensionAccessor(
        IProperty property, bool isStore, IMistType receiver, IReadOnlyList<IMistType> foreign, IStorageEffect effect)
    {
        if(BlockOf(property) is IExtensionBlock block && BlockClosing(block, receiver) is IClosingSubstitution closing)
        {
            effect.ReachProperty(property, isStore, closing);
            return;
        }

        effect.Mention(receiver);
        Foreign(foreign, effect);
    }

    public IMistType? ReceiverType(IFailureValue callee)
    {
        if(nodes.Kind(callee) != StorageNodeKind.MemberAccess)
        {
            return null;
        }

        var receiver = nodes.Receiver(callee);
        var found = receiver.Type;
        if(nodes.Kind(receiver) == StorageNodeKind.TypeReference)
        {
            found = nodes.ReferencedType(receiver);
        }

        if(nodes.IsConditional(callee))
        {
            return closings.NonVoidPortion(found);
        }

        return found;
    }

    public IConstructedType? ReceiverConstructed(IFailureValue access)
    {
        if(ReceiverType(access) is IMistType found && closings.Unwrap(found) is IConstructedType constructed)
        {
            return constructed;
        }

        return null;
    }

    private IExtensionBlock? BlockOf(IProperty property)
    {
        return KnownBlocks().GetValueOrDefault(property);
    }

    private Dictionary<IProperty, IExtensionBlock> KnownBlocks()
    {
        if(blocks is Dictionary<IProperty, IExtensionBlock> known)
        {
            return known;
        }

        var gathered = new Dictionary<IProperty, IExtensionBlock>(closings.PropertyIdentity);
        foreach(var block in closings.Blocks())
        {
            foreach(var declared in block.Properties)
            {
                gathered[declared] = block;
            }
        }

        blocks = gathered;
        return gathered;
    }

    private IClosingSubstitution? BlockClosing(IExtensionBlock block, IMistType receiver)
    {
        if(block.TypeParameters.Count == 0)
        {
            return closings.Empty;
        }

        if(closings.ReceiverShape(block) is IMistType declared
            && closings.Unify(block, declared, receiver) is IReadOnlyList<IMistType> arguments)
        {
            return closings.ForParameters(block, arguments);
        }

        return null;
    }
}