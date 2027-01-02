using Mist.ProgramModel.Contracts.Types;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Resolution;

/// <summary>
/// Every declared type a name in source denotes, with the type and assembly the name is written in.
/// Resolution keeps only what a name resolved to -- an alias is expanded, a nested type is reached through
/// its qualifier -- which is coherent to build on and leaves nothing behind to judge whether the name itself
/// was accessible where it was written; this is where the name survives. A clone's members are its
/// source's text bound again, so nothing is recorded under a <see cref="Model.Scopes.CloneScope"/>: the source's own
/// binding already recorded it.
/// </summary>
internal sealed class TypeNamingRegistry
{
    private readonly List<TypeNaming> namings = [];

    public IReadOnlyList<TypeNaming> Namings => namings;

    public void Absorb(TypeNamingRegistry attempted)
    {
        namings.AddRange(attempted.namings);
    }

    public void Add(TypeNaming naming)
    {
        namings.Add(naming);
    }
}

internal sealed class TypeNaming(IMistType named, SyntaxNode node, IMistType? writtenIn, IAssembly? writtenFor)
{
    public IMistType NamedType { get; } = named;

    public SyntaxNode Node { get; } = node;

    public IMistType? WrittenIn { get; } = writtenIn;

    public IAssembly? WrittenFor { get; } = writtenFor;
}