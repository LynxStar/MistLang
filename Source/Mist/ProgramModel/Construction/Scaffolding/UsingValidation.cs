using System.Collections.Immutable;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;

namespace Mist.ProgramModel.Construction.Scaffolding;

/// <summary>
/// Judges every using against the namespaces the program has. A file's own directive naming none is an
/// error at the directive; a project's implicit one is a warning, once per project and name, and is
/// withdrawn so the build can continue without it.
/// <para>
/// Runs once every source file and the ambient projection have registered their namespaces, because a
/// using may name one that only a later file, a referenced project or a CLR assembly declares, and
/// before any name is resolved, so that no file binds through a using its output will not carry.
/// </para>
/// </summary>
internal sealed class UsingValidation(BuilderContext context) : INamespaceImportSink
{
    public static void Run(BuilderContext context)
    {
        NamespaceImports.Run(context.PendingUsings, context.ProgramModel.Assemblies, new UsingValidation(context));
    }

    public bool IsKnown(string name)
    {
        return context.ProgramModel.IsKnownNamespace(name);
    }

    public void Reject(PendingUsing entry)
    {
        context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.UndefinedNamespace, entry.Directive, null, new NameValue(entry.NamespaceName));
    }

    public void Withdraw(IAssembly assembly, string name)
    {
        var scope = context.ScopeFor((MistAssembly)assembly);
        var location = assembly.ProjectPath is { } path ? (Location)new ProjectLocation(path, null)
            : new ExternalLocation(assembly.Name, "global using");
        context.Diagnostics.ReportTyped(
            ProgramModelDiagnostics.GlobalUsingUndefinedNamespace, location,
            new NameValue(name), new NameValue(assembly.Name));

        scope.WithdrawImport(name);
    }

    public void Replace(IAssembly assembly, ImmutableArray<string> names)
    {
        ((MistAssembly)assembly).GlobalUsings = names;
    }
}