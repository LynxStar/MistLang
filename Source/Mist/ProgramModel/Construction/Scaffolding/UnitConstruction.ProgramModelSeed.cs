using System.Collections.Immutable;
using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;

namespace Mist.ProgramModel.Construction.Scaffolding;

internal enum UnitBoundary
{
    Standard,
    Self,
    Reference,
}

internal interface IAssemblyRoutes
{
    bool IsStandard();
    string? OriginProject();
    IAssembly? StandardAssembly();
    IAssembly? SelfAssembly();
    IAssembly? ReferenceAssembly(string projectPath);
    IAssembly Missing(UnitBoundary boundary);
}

internal interface IUnitSite : IAssemblyRoutes
{
    CompilationUnitNode? Root();
    CompilationUnitNode MissingRoot();
    string SourcePath();
    string ProjectFolder();
    void OpenScope(IAssembly assembly);
    bool BuildNamespace(CompilationUnitNode root);
    int PendingCount();
    void BuildTypes(CompilationUnitNode root);
    IReadOnlyList<string> Imports();
    bool HasTopLevelMethod();
    void CreateUnit(UnitPlan plan);
    void Own(int index);
    void Publish();
}

internal sealed class UnitPlan
{
    public string RelativePath { get; }
    public ImmutableArray<string> Imports { get; }
    public bool HasTopLevelStatements { get; }
    public ImmutableArray<string> BlockNamespaces { get; }

    public UnitPlan(string relativePath, IReadOnlyList<string> imports, bool hasTopLevelStatements, ImmutableArray<string> blockNamespaces)
    {
        RelativePath = relativePath;
        var snapshot = ImmutableArray.CreateBuilder<string>(imports.Count);
        foreach(var name in imports)
        {
            snapshot.Add(name);
        }

        Imports = snapshot.ToImmutable();
        HasTopLevelStatements = hasTopLevelStatements;
        BlockNamespaces = blockNamespaces;
    }
}

internal static class UnitConstruction
{
    public static bool Build(IUnitSite site, ISourcePaths paths)
    {
        var root = site.Root() ?? site.MissingRoot();
        // The assembly is resolved before the file scope because it decides which implicit usings
        // this file resolves through.
        site.OpenScope(Route(site));
        if(!site.BuildNamespace(root))
        {
            return false;
        }

        var firstExtension = site.PendingCount();
        site.BuildTypes(root);
        var relativePath = SourcePaths.RelativeFolder(site.SourcePath(), site.ProjectFolder(), paths);
        site.CreateUnit(new UnitPlan(relativePath, site.Imports(), site.HasTopLevelMethod(), BlockNamespaceName.DeclaredIn(root)));
        for(var i = firstExtension; i < site.PendingCount(); i++)
        {
            site.Own(i);
        }

        site.Publish();
        return true;
    }

    public static IAssembly Route(IAssemblyRoutes routes)
    {
        if(routes.IsStandard())
        {
            return routes.StandardAssembly() ?? routes.Missing(UnitBoundary.Standard);
        }

        if(routes.OriginProject() is string projectPath)
        {
            return routes.ReferenceAssembly(projectPath) ?? routes.Missing(UnitBoundary.Reference);
        }

        return routes.SelfAssembly() ?? routes.Missing(UnitBoundary.Self);
    }
}