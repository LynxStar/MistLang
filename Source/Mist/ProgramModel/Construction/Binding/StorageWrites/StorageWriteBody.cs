using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding.StorageWrites;

/// <summary>
/// Shows a collected <see cref="StorageEffect"/> to the propagation as contracts, and answers for a call by applying
/// its substitution. It goes when the collector and the substitutions are Mist's.
/// </summary>
internal sealed class StorageWriteBody(HashSet<TypeParameter> scope, StorageEffects reader, TypeInterner interner) : IStorageWriteBody
{
    public StorageEffect Effect { get; } = new();

    public IReadOnlyCollection<ITypeParameter> Direct => Effect.Direct;

    public IReadOnlyCollection<ITypeParameter> Defaulted => Effect.Defaulted;

    public IReadOnlyCollection<ITypeParameter> Constructed => Effect.Constructed;

    public int CallCount => Effect.Edges.Count;

    public bool IsInScope(ITypeParameter parameter)
    {
        return scope.Contains((TypeParameter)parameter);
    }

    public (IStorageWriteMember, bool) CalleeOf(int call)
    {
        var edge = Effect.Edges[call];
        return ((IStorageWriteMember)StorageWriteSummaries.Canonical(edge.Callee), edge.Side.HasFlag(StorageAccess.Write));
    }

    public IReadOnlyCollection<ITypeParameter> Passed(int call, ITypeParameter parameter)
    {
        return TypeParameterOccurrences.In(Closed(call, parameter));
    }

    public void TakeDefault(int call, ITypeParameter parameter)
    {
        reader.DefaultOf(Closed(call, parameter), Effect);
    }

    public void Construct(int call, ITypeParameter parameter)
    {
        reader.ConstructionOf(Closed(call, parameter), Effect);
    }

    private IMistType Closed(int call, ITypeParameter parameter)
    {
        return Effect.Edges[call].Substitution.Apply(parameter, interner);
    }
}

internal sealed class StorageWriteSignatures : IStorageWriteSignatures
{
    public static readonly StorageWriteSignatures Instance = new();

    public IReadOnlyCollection<ITypeParameter> WritesOf(IStorageWriteMember member, bool isStore)
    {
        return StorageWriteSummaries.FromSignature(member, isStore ? StorageAccess.Write : StorageAccess.Read);
    }
}