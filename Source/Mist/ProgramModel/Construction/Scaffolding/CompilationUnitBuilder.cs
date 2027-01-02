using Mist.Generated;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Scopes;
using DriverCompilationUnit = Mist.Driver.Contracts.CompilationUnit;
using ModelCompilationUnit = Mist.ProgramModel.Model.CompilationUnit;

namespace Mist.ProgramModel.Construction.Scaffolding;

internal sealed class CompilationUnitBuilder
{
    private readonly BuilderContext context;
    private readonly NamespaceBuilder namespaceBuilder;
    private readonly TypeBuilder typeBuilder;

    public CompilationUnitBuilder(BuilderContext context)
    {
        this.context = context;
        namespaceBuilder = new NamespaceBuilder(context);
        typeBuilder = new TypeBuilder(context);
    }

    public Scope? Build(DriverCompilationUnit unit)
    {
        var site = new Site(this, unit);
        return UnitConstruction.Build(site, PlatformPaths.Instance) ? site.FileScope : null;
    }

    private sealed class Site(CompilationUnitBuilder builder, DriverCompilationUnit unit) : IUnitSite
    {
        private readonly BuilderContext context = builder.context;
        private MistAssembly? owner;
        private string? fileNamespace;
        private TypeBuilderResult? types;
        private ModelCompilationUnit? modelUnit;

        public FileScope? FileScope { get; private set; }

        public CompilationUnitNode? Root()
        {
            return unit.Ast as CompilationUnitNode;
        }

        public CompilationUnitNode MissingRoot()
        {
            throw new InvalidOperationException($"ICE: unit '{unit.Source.Path}' has no parsed compilation root.");
        }

        public bool IsStandard()
        {
            return unit.IsStdlib;
        }

        public string? OriginProject()
        {
            return unit.OriginProjectPath;
        }

        public IAssembly? StandardAssembly()
        {
            return context.ProgramModel.StandardAssembly;
        }

        public IAssembly? SelfAssembly()
        {
            return context.ProgramModel.SelfAssembly;
        }

        public IAssembly? ReferenceAssembly(string projectPath)
        {
            return context.ProgramModel.FindReferenceAssembly(projectPath);
        }

        public IAssembly Missing(UnitBoundary boundary)
        {
            // Referenced assemblies come from the compilation's project list, which the driver
            // populates alongside the units themselves. A unit citing a project that is not
            // there means the two disagree.
            throw new InvalidOperationException(boundary switch
            {
                UnitBoundary.Standard => "ICE: a stdlib unit was processed but the compilation did not report "
                    + "loading the standard library.",
                UnitBoundary.Self => "ICE: a compilation unit was processed before the self assembly was established.",
                _ => $"ICE: unit '{unit.Source.Path}' cites referenced project "
                    + $"'{unit.OriginProjectPath}', which is absent from the compilation's project list.",
            });
        }

        public string SourcePath()
        {
            return unit.Source.Path;
        }

        public string ProjectFolder()
        {
            return unit.ProjectFolder;
        }

        public void OpenScope(IAssembly assembly)
        {
            owner = (MistAssembly)assembly;
            FileScope = new FileScope(context.ScopeFor(owner), context.ProgramModel, context.Diagnostics);
        }

        public bool BuildNamespace(CompilationUnitNode root)
        {
            fileNamespace = builder.namespaceBuilder.Build(FileScope!, root, unit.Source, unit.NamespaceRoot, unit.ProjectFolder);
            return fileNamespace is not null;
        }

        public int PendingCount()
        {
            return context.PendingExtensions.Count;
        }

        public void BuildTypes(CompilationUnitNode root)
        {
            types = builder.typeBuilder.Build(FileScope!, fileNamespace!, root, owner!);
        }

        public IReadOnlyList<string> Imports()
        {
            return FileScope!.Imports;
        }

        public bool HasTopLevelMethod()
        {
            return types!.TopLevelMethod is not null;
        }

        public void CreateUnit(UnitPlan plan)
        {
            modelUnit = new ModelCompilationUnit
            {
                SourcePath = unit.Source.Path,
                RelativePath = plan.RelativePath,
                Usings = plan.Imports,
                HasTopLevelStatements = plan.HasTopLevelStatements,
                TopLevelMethod = types!.TopLevelMethod,
                BlockNamespaces = plan.BlockNamespaces,
            };
            modelUnit.Types.AddRange(types.Types);
        }

        public void Own(int index)
        {
            context.PendingExtensions[index].Unit = modelUnit;
            context.PendingExtensions[index].Assembly = owner;
        }

        public void Publish()
        {
            owner!.CompilationUnits.Add(modelUnit!);
        }
    }
}