using System.Collections.Immutable;
using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Construction.Scaffolding;

internal interface INamespaceImportSink
{
    bool IsKnown(string name);
    void Reject(PendingUsing entry);
    void Withdraw(IAssembly assembly, string name);
    void Replace(IAssembly assembly, ImmutableArray<string> names);
}

internal static class NamespaceImports
{
    public static void Run(IReadOnlyList<PendingUsing> pending, IReadOnlyList<IAssembly> assemblies, INamespaceImportSink sink)
    {
        foreach(var entry in pending)
        {
            if(!sink.IsKnown(entry.NamespaceName))
            {
                sink.Reject(entry);
            }
        }

        foreach(var assembly in assemblies)
        {
            ValidateGlobals(assembly, sink);
        }
    }

    private static void ValidateGlobals(IAssembly assembly, INamespaceImportSink sink)
    {
        var imports = assembly.GlobalUsings;
        if(imports.Count == 0)
        {
            return;
        }

        var missing = new HashSet<string>(StringComparer.Ordinal);
        foreach(var name in imports)
        {
            if(!sink.IsKnown(name) && missing.Add(name))
            {
                sink.Withdraw(assembly, name);
            }
        }

        if(missing.Count == 0)
        {
            return;
        }

        var retained = ImmutableArray.CreateBuilder<string>();
        foreach(var name in imports)
        {
            if(!missing.Contains(name))
            {
                retained.Add(name);
            }
        }

        sink.Replace(assembly, retained.ToImmutable());
    }
}