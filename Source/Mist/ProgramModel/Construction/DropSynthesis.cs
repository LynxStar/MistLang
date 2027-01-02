using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction;

internal static class DropSynthesis
{
    private static DropFacts Defaults { get; } = new(CloneDerivation.Empty);

    public static void Run(IEnumerable<IMistType> sourceTypes)
    {
        new DropHierarchy(Defaults).Run(sourceTypes.OfType<MistType>());
    }

    public static void MarkSubclassDrops(IReadOnlyList<ConcreteType> types)
    {
        new DropHierarchy(Defaults).MarkSubclassDrops(types);
    }

    public static bool Synthesizes(CloneDerivation clones, ConcreteType type)
    {
        return new DropDecisions(new DropFacts(clones)).Synthesizes(type);
    }

    public static bool SynthesizesInChain(CloneDerivation clones, ConcreteType type)
    {
        return new DropDecisions(new DropFacts(clones)).SynthesizesInChain(type);
    }

    public static bool HoldsDrops(ConcreteType type)
    {
        return DropDecisions.HoldsDrops(Defaults, type);
    }

    public static bool Droppable(CloneDerivation clones, IMistType type)
    {
        return new DropDecisions(new DropFacts(clones)).Droppable(type);
    }

    public static bool InheritsDisposal(IMistType type)
    {
        return DropDecisions.InheritsDisposal(Defaults, type);
    }

    private sealed class DropFacts(CloneDerivation clones) : IDropFacts
    {
        public IEqualityComparer<IConcreteType> Identity => ReferenceEqualityComparer.Instance;

        public bool Marked(IConcreteType type)
        {
            return ((ConcreteType)type).DropsInSubclass;
        }

        public void Mark(IConcreteType type)
        {
            ((ConcreteType)type).DropsInSubclass = true;
        }

        public bool Disposable(IConcreteType type)
        {
            return ((ConcreteType)type).IsDisposableDrop;
        }

        public bool Owned(IConcreteType type)
        {
            return OwnedDeclarations.IsOwned(type);
        }

        public IEnumerable<IMistType> Storage(IConcreteType type)
        {
            return InstanceStorage.Layout((ConcreteType)type).SelectMany(InstanceStorage.Of).Select(slot => slot.Type);
        }

        public IMistType? ArrayElement(IMistType type)
        {
            return OwnedTypes.DroppableArrayElement(type, clones);
        }

        public IReadOnlyList<IMistType> Payloads(IMistType type)
        {
            return ResultTransfers.Payloads(type);
        }

        public IUnionType? Union(IMistType type)
        {
            return UnionMembers.Union(type);
        }

        public IMistType? Inner(IUnionType union)
        {
            return OptionalUnion.InnerType(union);
        }

        public bool Awaits(IMistType type)
        {
            return TaskResult.Awaits(type);
        }

        public bool IsTask(IMistType type)
        {
            return TaskResult.IsTask(type);
        }
    }
}