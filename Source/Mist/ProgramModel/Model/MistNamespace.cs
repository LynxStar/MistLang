using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Model;

/// <summary>
/// Holds the declarations active only where the namespace is imported; types live in the flat
/// <see cref="ProgramModel.TypesByFQN"/> instead.
/// </summary>
public sealed class MistNamespace(string fullyQualifiedName) : INamespace
{
    public string FullyQualifiedName { get; } = fullyQualifiedName;

    private readonly Dictionary<IMistType, List<ExtensionBlock>> extensions = [];
    private Action? projection;

    /// <summary>
    /// Keyed by resolved receiver type, so filled in Phase 2. Reading it first projects the blocks the ambient
    /// types declare here, which come before every written one. <see cref="RegisteredExtensions"/> leaves them
    /// unprojected, for a walk over every namespace that has nothing to say of them.
    /// </summary>
    internal Dictionary<IMistType, List<ExtensionBlock>> Extensions
    {
        get
        {
            if(projection is { } pending)
            {
                projection = null;
                pending();
            }

            return extensions;
        }
    }

    internal IEnumerable<ExtensionBlock> RegisteredExtensions => extensions.Values.SelectMany(blocks => blocks);

    internal void DeferExtensions(Action project)
    {
        projection = project;
    }

    IReadOnlyDictionary<IMistType, IReadOnlyList<IExtensionBlock>> INamespace.Extensions =>
        Extensions.ToDictionary(
            kvp => kvp.Key,
            kvp => (IReadOnlyList<IExtensionBlock>)kvp.Value);
}