using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.StorageWrites;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;

namespace Mist.Tests.Semantics;

internal sealed class StorageStepLog : IStorageClosings, IStorageRoutines, IStorageEffect
{
    public List<string> Steps { get; } = [];

    public List<ExtensionBlock> Extensions { get; } = [];

    public int BlockReads { get; private set; }

    public IMistType? Present { get; set; }

    public IConstructedType? Receiver { get; private set; }

    public IReadOnlyList<IConstructedType>? Path { get; private set; }

    public IReadOnlyList<IMistType>? Unified { get; set; }

    public object? Dispatched { get; private set; }

    public IReadOnlyList<IMistType>? BlockArguments { get; private set; }

    public IEqualityComparer<IProperty> PropertyIdentity => ReferenceEqualityComparer.Instance;

    public IClosingSubstitution Empty => TypeSubstitution.Empty;

    public void Mention(IMistType stored)
    {
        Steps.Add($"mentions {stored.Name}");
    }

    public void ReachProperty(IProperty property, bool isStore, IClosingSubstitution closing)
    {
        Steps.Add($"{property.Name} {(isStore ? "store" : "read")}");
    }

    public void ReachIndexer(IIndexer indexer, bool isStore, IClosingSubstitution closing)
    {
        Steps.Add($"[] {(isStore ? "store" : "read")}");
    }

    public void Call(IFailureValue invocation)
    {
        Dispatch("call", invocation);
    }

    public void Construction(IFailureValue creation)
    {
        Dispatch("construction", creation);
    }

    public void DefaultOf(IMistType defaulted)
    {
        Dispatch("default", defaulted);
    }

    public void Operator(IMethod applied, IReadOnlyList<IMistType> operands)
    {
        Dispatch($"operator({string.Join(' ', operands.Select(operand => operand.Name))})", applied);
    }

    public void Enumeration(object loop)
    {
        Dispatch("enumeration", loop);
    }

    public IMistType Unwrap(IMistType written)
    {
        return Ancestry.Unwrap(written);
    }

    public IMistType NonVoidPortion(IMistType written)
    {
        return Present ?? written;
    }

    public bool IsDeclaredByType(IProperty property)
    {
        return ((Property)property).DeclaringType is not null;
    }

    public IMemberType? DeclaringType(IIndexer indexer)
    {
        return ((Indexer)indexer).DeclaringType;
    }

    public IEnumerable<IExtensionBlock> Blocks()
    {
        BlockReads++;
        return Extensions;
    }

    public IMistType? ReceiverShape(IExtensionBlock block)
    {
        return ((ExtensionBlock)block).ResolvedReceiverType;
    }

    public IReadOnlyList<IMistType>? Unify(IExtensionBlock block, IMistType declared, IMistType receiver)
    {
        return Unified;
    }

    public IClosingSubstitution ForParameters(IExtensionBlock block, IReadOnlyList<IMistType> arguments)
    {
        Steps.Add($"closes {block.ReceiverParameterName}");
        BlockArguments = arguments;
        return Empty;
    }

    public IClosingSubstitution ForPath(IConstructedType? receiver, IReadOnlyList<IConstructedType> path)
    {
        Receiver = receiver;
        Path = path;
        return Empty;
    }

    public IClosingSubstitution? Inherited(IMistType receiver, IMemberType declaring)
    {
        return ReferenceEquals(receiver, declaring) ? Empty : null;
    }

    private void Dispatch(string step, object subject)
    {
        Steps.Add(step);
        Dispatched = subject;
    }
}