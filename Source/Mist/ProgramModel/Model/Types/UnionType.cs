using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.ProgramModel.Model.Types;

/// <summary>
/// Not registered in a namespace; constructed during type resolution. Constituents are canonical by
/// construction: flattened, deduplicated and sorted, so spelling order never reaches identity.
/// <see cref="NormalizeConstituents"/> is the one definition of that form, shared by the interner and
/// by substitution's interner-less path. The qualified name is built from constituent QUALIFIED names
/// because the conversion relation compares types by that name, and two unions over same-named types
/// from different namespaces must not collide.
/// </summary>
internal sealed class UnionType : MistType, IUnionType
{
    public UnionType(IReadOnlyList<IMistType> constituents)
        : base(
            string.Join(" | ", constituents.Select(c => c.Name)),
            string.Join(" | ", constituents.Select(c => c.FullyQualifiedName)),
            new Scope(null),
            declaringType: null)
    {
        Constituents = constituents;
    }

    public IReadOnlyList<IMistType> Constituents { get; }

    IReadOnlyList<IMistType> IUnionType.Constituents => Constituents;

    public static List<IMistType> NormalizeConstituents(IReadOnlyList<IMistType> constituents)
    {
        return UnionCanonicalization.Normalize(constituents, TypeIdentity.DiffersAtMostInTupleNames);
    }
}