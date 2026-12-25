using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Storm.Runtime;

namespace Mist.ProgramModel.Model;

internal sealed class ConformanceDeclaration(
    IMistType conformingType,
    IMistType abstractType,
    string namespaceName,
    IReadOnlyList<MemberMapping> mappings,
    IReadOnlyList<string> unresolvedTargets,
    SyntaxNode declarationNode) : IConformanceDeclaration
{
    public IMistType ConformingType { get; } = conformingType;

    public IMistType AbstractType { get; } = abstractType;

    public string NamespaceName { get; } = namespaceName;

    public IReadOnlyList<MemberMapping> Mappings { get; } = mappings;

    /// <summary>
    /// The slot names of mappings the builder refused and reported. Kept so a rule counting unanswered
    /// slots treats each as answered: the author did map it, and the mapping's fault has one complaint
    /// already.
    /// </summary>
    public IReadOnlyList<string> UnresolvedTargets { get; } = unresolvedTargets;

    internal SyntaxNode DeclarationNode { get; } = declarationNode;

    internal MistAssembly? Assembly { get; init; }

    IReadOnlyList<IMemberMapping> IConformanceDeclaration.Mappings => Mappings;
}

internal abstract class MemberMapping(string sourceName, string targetName, IMistType declarer) : IMemberMapping
{
    public string SourceName { get; } = sourceName;

    public string TargetName { get; } = targetName;

    /// <summary>
    /// Not always the abstract the with block names, since a slot can be inherited: C# rejects an
    /// explicit implementation that names an inheriting interface.
    /// </summary>
    public IMistType Declarer { get; } = declarer;
}

internal sealed class MethodMapping(Method source, Method target, IMistType declarer)
    : MemberMapping(source.Name, target.Name, declarer)
{
    public Method Source { get; } = source;

    /// <summary>The slot with the abstract's arguments applied, which is a copy of <see cref="DeclaredSlot"/> when they change it.</summary>
    public Method Target { get; } = target;

    public Method DeclaredSlot { get; init; } = target;

    public MappedMethodDispatch? Dispatch { get; init; }
}

internal sealed record MappedMethodDispatch(IMistType Receiver, bool CastResult, Method? OpenSlot = null);

internal sealed class PropertyMapping(Property source, Property target, IMistType declarer)
    : MemberMapping(source.Name, target.Name, declarer)
{
    public Property Source { get; } = source;

    public Property Target { get; } = target;
}