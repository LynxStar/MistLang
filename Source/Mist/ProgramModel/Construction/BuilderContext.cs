using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding.StorageWrites;
using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Construction.Scaffolding;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.ProgramModel.Construction;

internal sealed class BuilderContext
{
    private readonly ProgramScope programScope;
    private readonly Dictionary<MistAssembly, AssemblyScope> assemblyScopes;

    public BuilderContext(
        Model.ProgramModel programModel,
        DiagnosticBag diagnostics,
        IAmbientTypeProvider ambientProvider)
    {
        assemblyScopes = [];
        StorageWrites = new StorageWriteSummaries();
        ProgramModel = programModel;
        Diagnostics = diagnostics;
        AmbientProvider = ambientProvider;
        programScope = new ProgramScope(programModel);
        Resolver = new ScopeResolver(this);
        Domains = new TypeParameterDomainResolver(this, Resolver);
        Bases = new BaseTypeResolver(this, Resolver);
        Attributes = new AttributeBuilder(this);
    }

    internal BuilderContext(BuilderContext parent, object? probeOwner, bool isolateTypes = false)
    {
        var records = new BindingRecords(parent.ProgramModel.Records, probeOwner, isolateTypes);
        ProgramModel = new Model.ProgramModel(parent.ProgramModel, records);
        Diagnostics = parent.Diagnostics.Fork();
        AmbientProvider = parent.AmbientProvider;
        programScope = parent.programScope;
        assemblyScopes = parent.assemblyScopes;
        StorageWrites = parent.StorageWrites;
        Resolver = new ScopeResolver(this, parent.Resolver);
        Domains = new TypeParameterDomainResolver(this, Resolver, parent.Domains.IsSettled);
        Bases = new BaseTypeResolver(this, Resolver);
        Attributes = new AttributeBuilder(this);
    }

    /// <summary>
    /// The level holding an assembly's implicit usings, and the parent of every file scope belonging
    /// to it. Interned per assembly so that two files of one project share a level, which is what
    /// makes an ambiguity between two implicit usings detectable at all.
    /// <para>
    /// The <see cref="ProgramScope"/> above them is not exposed: nothing outside the chain needs it,
    /// because the queries that are not chain walks go to <see cref="ProgramModel"/> instead.
    /// </para>
    /// </summary>
    public AssemblyScope ScopeFor(MistAssembly assembly)
    {
        if(!assemblyScopes.TryGetValue(assembly, out var scope))
        {
            scope = new AssemblyScope(programScope, assembly, ProgramModel, Diagnostics);
            assemblyScopes[assembly] = scope;
        }

        return scope;
    }

    public TypeParameterDomainResolver Domains { get; }

    public BaseTypeResolver Bases { get; }

    public Model.ProgramModel ProgramModel { get; }

    public DiagnosticBag Diagnostics { get; }

    public IAmbientTypeProvider AmbientProvider { get; }

    public ScopeResolver Resolver { get; }

    public AttributeBuilder Attributes { get; }

    public StorageWriteSummaries StorageWrites { get; }

    /// <summary>
    /// Collected in Phase 1 and judged by <see cref="UsingValidation"/>.
    /// </summary>
    public List<PendingUsing> PendingUsings { get; } = [];

    public List<PendingExtension> PendingExtensions { get; } = [];

    public List<PendingConformance> PendingConformances { get; } = [];
}