using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding.StorageWrites;

/// <summary>
/// A call from one member's body into another's classification. The substitution binds the callee's type
/// parameters in terms of the caller's.
/// </summary>
internal readonly record struct StorageEdge(object Callee, StorageAccess Side, TypeSubstitution Substitution);

/// <summary>
/// What one body does to storage typed by type parameters, before any callee's classification is
/// known: the parameters whose storage it writes itself, or hands to a callee no body can be read for,
/// the parameters it takes the default of or constructs, which runs whatever a caller closes them with, and the calls
/// whose classifications it inherits.
/// </summary>
internal sealed class StorageEffect : IStorageEffect
{
    public HashSet<TypeParameter> Direct { get; } = new(ReferenceEqualityComparer.Instance);

    public HashSet<TypeParameter> Defaulted { get; } = new(ReferenceEqualityComparer.Instance);

    public HashSet<TypeParameter> Constructed { get; } = new(ReferenceEqualityComparer.Instance);

    public List<StorageEdge> Edges { get; } = [];

    public void Absorb(StorageEffect other)
    {
        Direct.UnionWith(other.Direct);
        Defaulted.UnionWith(other.Defaulted);
        Constructed.UnionWith(other.Constructed);
        Edges.AddRange(other.Edges);
    }

    void IStorageEffect.Mention(IMistType stored)
    {
        TypeParameterOccurrences.Collect(stored, Direct);
    }

    void IStorageEffect.ReachProperty(IProperty property, bool isStore, IClosingSubstitution closing)
    {
        Reach(property, isStore, closing);
    }

    void IStorageEffect.ReachIndexer(IIndexer indexer, bool isStore, IClosingSubstitution closing)
    {
        Reach(indexer, isStore, closing);
    }

    private void Reach(object member, bool isStore, IClosingSubstitution closing)
    {
        Edges.Add(new StorageEdge(member, isStore ? StorageAccess.Write : StorageAccess.Read, (TypeSubstitution)closing));
    }
}