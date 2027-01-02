using Mist.Generated;

namespace Mist.ProgramModel.Construction.Scaffolding;

internal sealed class PendingUsing
{
    public UsingDeclarationNode Directive { get; }
    public string NamespaceName { get; }

    public PendingUsing(UsingDeclarationNode directive, string namespaceName)
    {
        Directive = directive;
        NamespaceName = namespaceName;
    }
}