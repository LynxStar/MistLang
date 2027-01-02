using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Model.Scopes;

/// <summary>
/// One namespace level, for a block namespace or a file's own. Declares nothing itself: types written
/// inside are registered into the program model under this namespace and read back out here, so
/// same-namespace scoping covers the parts other files contributed.
/// </summary>
internal sealed class NamespaceScope(Scope parent, string namespaceName, ProgramModel programModel)
    : Scope(parent), INamespaceLookup
{
    /// <summary>
    /// Explicit when written as <c>namespace X</c>, inferred from the file's path otherwise. Nothing
    /// here can tell the difference, and nothing should.
    /// </summary>
    public string NamespaceName => namespaceName;

    IMistType? INamespaceLookup.FindType(string container, string name)
    {
        return programModel.FindType(container, name);
    }

    bool INamespaceLookup.IsKnownNamespace(string name)
    {
        return programModel.IsKnownNamespace(name);
    }

    LookupResult INamespaceLookup.NamespaceNamed(string name)
    {
        return new NamespaceResult(name);
    }

    /// <summary>
    /// A namespace nested in this one, which a further qualification can step off, is checked after
    /// types. A valid program cannot declare both, so the order is only ever a tiebreak.
    /// </summary>
    protected override LookupResult LookupSelf(LookupRequest request)
    {
        return NamespaceLookup.Resolve(namespaceName, request.Name, this);
    }
}