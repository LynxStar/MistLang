using System.Collections.Immutable;
using Mist.Backends.Contracts;
using Mist.Backends.CSharpTranspiler.AmbientProvider;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.Driver.Contracts;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Types;
using CompilationUnit = Mist.ProgramModel.Model.CompilationUnit;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal sealed partial class CSharpEmitterV2
{
    private readonly IProgramModel programModel;

    private readonly CompilerOptions options;
    private readonly ImmutableArray<string> referencePaths;
    private readonly DiagnosticBag diagnostics;
    private readonly Func<string, Type?> clrType;
    private readonly ImmutableArray<ExternalAssembly> externalAssemblies;
    private readonly ImmutableArray<ComposedProject> composedProjects;
    private readonly ImmutableArray<string> runtimeIdentifiers;
    private readonly ImmutableArray<RuntimeAsset> runtimeAssets;
    private readonly SlotRefinements? refinements;
    private readonly List<string> emittedFiles = [];
    private readonly Dictionary<string, DeclarationOrigin> unitOrigins = [];

    public CSharpEmitterV2(
        IProgramModel programModel,
        CompilerOptions options,
        ImmutableArray<string> referencePaths,
        DiagnosticBag diagnostics,
        Func<string, Type?> clrType,
        ImmutableArray<ExternalAssembly> externalAssemblies = default,
        ImmutableArray<ComposedProject> composedProjects = default,
        ImmutableArray<string> runtimeIdentifiers = default,
        ImmutableArray<RuntimeAsset> runtimeAssets = default,
        SlotRefinements? refinements = null)
    {
        this.refinements = refinements;
        this.runtimeIdentifiers = runtimeIdentifiers;
        this.runtimeAssets = runtimeAssets;
        this.programModel = programModel;
        this.options = options;
        this.referencePaths = referencePaths;
        this.diagnostics = diagnostics;
        this.clrType = clrType;
        this.externalAssemblies = externalAssemblies;
        this.composedProjects = composedProjects;
    }

    public int EmittedFileCount => emittedFiles.Count;

    public int RuntimeAssetsDeployed { get; private set; }

    /// <summary>
    /// One C# file per Mist file, which is what preserves file scope: a file's using
    /// directives reach its own types and nothing else, exactly as they do in the source.
    /// Emitting per TYPE instead would either lose the usings or leak one file's imports
    /// into another's.
    /// </summary>
    public CompilerResult Emit()
    {
        diagnostics.Stage = PipelineStage.Backend;
        using var report = SpikeReport.Start();
        var startup = Transpile();
        report?.Split("emission");
        if(startup is null)
        {
            return new CompilerResult(false, null, diagnostics.ToImmutableArray());
        }

        var binDir = options.BinDirectory;
        _ = Directory.CreateDirectory(binDir);

        var compileResult = CSharpCompilationDriver.Compile(
            options.OutputDirectory,
            binDir,
            options.ProjectName,
            diagnostics,
            emittedFileCount: emittedFiles.Count,
            mainTypeName: startup.MainTypeName,
            additionalReferencePaths: referencePaths,
            outputType: options.OutputType,
            externalAssemblies: externalAssemblies,
            composedProjects: composedProjects,
            declarationOrigins: FacadeTypeSelection.Origins(emittedFiles, unitOrigins),
            frameworkReferences: options.FrameworkReferences,
            runtimeIdentifiers: runtimeIdentifiers,
            runtimeAssets: runtimeAssets);

        report?.Split("compile");
        if(!compileResult.Succeeded)
        {
            return new CompilerResult(false, null, diagnostics.ToImmutableArray(), compileResult.Native);
        }

        RuntimeAssetsDeployed = compileResult.RuntimeAssetsDeployed;
        return new CompilerResult(true, compileResult.PrimaryArtifactPath, diagnostics.ToImmutableArray(), compileResult.Native);
    }

    /// <summary>
    /// Everything short of compiling the C#: the sources and the project file on disk, and what the
    /// program starts at, or null when a Mist error means there is nothing worth compiling.
    /// </summary>
    internal Startup? Transpile()
    {
        using var emission = EmissionDiagnostics.Enter(diagnostics);
        using var viewedBodies = ViewedBodies.Enter((ProgramModel.Model.ProgramModel)programModel);
        using var staticDefaults = StaticDefaults.Enter((ProgramModel.Model.ProgramModel)programModel);
        using var graphs = FlowGraphs.Enter((ProgramModel.Model.ProgramModel)programModel);
        if(Startup.Of(programModel, options) is not { } startup)
        {
            return null;
        }

        FlowGraphs.Shared.PublishConstructors((ProgramModel.Model.ProgramModel)programModel);
        var carriesEntryPoint = programModel.Assemblies.Any(assembly => assembly.EntryPoints.Count > 0);

        var outputDir = options.OutputDirectory;
        _ = Directory.CreateDirectory(outputDir);

        ContextLowering.Reset();
        LifetimeLowering.Reset();
        IndexerLocations.Reset();
        using var initializerConstructors = InitializerConstructors.Enter(diagnostics);
        InitializerWrites.Reset();
        PackedEmitter.Reset();
        ConstructorConstraintInterfaces.Reset();
        BorrowMarker.Used = false;
        UnknownEntries.Used = false;
        UnknownReturns.Used = false;
        BorrowedCarrier.UsesOptional = false;
        AsyncLoanRuntime.Used = false;
        GenericReadonlyLoan.Used = false;
        NullableLocations.Reset();
        ArrayLowering.Reset();
        HeldFactories.Reset();
        ArrayEnumeration.Reset();
        StaticHolders.Reset();
        ClosingWitnesses.Reset();
        TaskCombinators.Reset();
        InvariantCulture.Reset();
        ClrExceptionKeys.Reset();
        ExchangeLowering.Reset();
        StoredLists.Reset();
        FlagChanges.Reset();
        ClrOutEnums.Reset();
        using var construction = ConstructionLowering.Enter();
        CapturedReceivers.Reset();
        UnknownClosings.Reset();
        BodyEmitter.ResetTemporaries();
        using var namedDefaults = NamedDefaults.Enter(EmittedSources.Bodies((ProgramModel.Model.ProgramModel)programModel));
        using var replaced = ReplacedProperties.Enter((ProgramModel.Model.ProgramModel)programModel);
        using var promotion = AsyncPromotion.Enter((ProgramModel.Model.ProgramModel)programModel);
        using var readonlySetters = ReadonlySetters.Enter((ProgramModel.Model.ProgramModel)programModel);
        var closures = ConstraintClosureMap.Build((ProgramModel.Model.ProgramModel)programModel, diagnostics);
        using var supply = IntrinsicSupply.Enter((ProgramModel.Model.ProgramModel)programModel, clrType);
        using var routes = SlotRoutes.Enter((ProgramModel.Model.ProgramModel)programModel);
        using var properties = ClosingProperties.Enter((ProgramModel.Model.ProgramModel)programModel);
        using var predicates = SlotPredicates.Enter(refinements);
        var model = (ProgramModel.Model.ProgramModel)programModel;
        using var enumAttributes = EnumAttributes.Enter(model);
        using var classBounds = ClassBounds.Enter(model);
        using var enumObjects = EnumObjects.Enter(model);
        var constructionCount = model.TypeInterner.ConstructedTypes.Count;

        // A growing width can keep union specialization from finishing its own instance discovery.
        if(!DiscoverMonomorphs(model))
        {
            return null;
        }

        using var copyReach = CopyReach.Enter(model, monomorphs.Select(monomorph => monomorph.Definition));
        using var viewAccess = UnknownViewAccess.Enter(model);
        using var binding = RuntimeBinding.Enter(model);
        using var slotOptionals = SlotOptionals.Enter(model);
        using var copied = SlotBases.Withholding(SlotBases.Withheld(model));
        using var erased = SlotBases.Enter(SlotBases.Erased(model), []);
        using var specialization = SpecializeUnions(model);
        if(diagnostics.Admitted.Any(diagnostic => diagnostic.Number == BackendDiagnostics.UnboundedSpecialization.Number))
        {
            return null;
        }

        using var madeClosings = MadeClosings.Enter(model);
        using var passed = PassedClosings.Enter(model);
        using var witnesses = ClosingWitnesses.Enter((ProgramModel.Model.ProgramModel)programModel, diagnostics, closures);
        using var heldUnions = HeldUnions.Enter(model);
        using var representation = StampRepresentation.Enter((ProgramModel.Model.ProgramModel)programModel);
        using var bases = SlotBases.Enter((ProgramModel.Model.ProgramModel)programModel);
        using var receiverSignatures = AsyncReceiverSignatures.Enter((ProgramModel.Model.ProgramModel)programModel);
        using var ceiling = DelegateCeiling.Enter((ProgramModel.Model.ProgramModel)programModel, diagnostics);
        using var fills = NativeSlotFills.Enter((ProgramModel.Model.ProgramModel)programModel);
        ConstructionLowering.DiscoverCalls((ProgramModel.Model.ProgramModel)programModel);
        if(StorageLimits.Refused(model, diagnostics) || AsyncMemberUses.Refused(model, diagnostics) || StackSuspensions.Refused(model, diagnostics))
        {
            return null;
        }

        using var nullability = NativeSlotNullability.Enter((ProgramModel.Model.ProgramModel)programModel);
        using var stamping = StorageStamping.Enter((ProgramModel.Model.ProgramModel)programModel);
        using var declared = ErasedArguments.Enter(SourceTypes.Of(model)
            .Concat(model.TypesByFQN.Values.OfType<MistType>().Where(type => !type.Assembly.HasMistSource)));
        using var demand = CloneDemand.Enter((ProgramModel.Model.ProgramModel)programModel);
        using var carriedOperators = CarriedOperatorUses.Enter();
        using var initializerAccessors = new InitializerAccessors(diagnostics);
        using var anchors = SlotAnchors.Enter([]);
        var unions = ClosedUnions().ToList();
        using var unionNames = UnionCarrierNames.Disambiguating(unions);
        using var unionCarriers = UnionCarriers.Enter(unions, EmittedSources.Types(model).OfType<ClassType>());
        using var overloads = OverloadNames.Enter((ProgramModel.Model.ProgramModel)programModel);
        using var chainGuards = ChainGuards.Enter(EmittedSources.Types(model).OfType<ConcreteType>());
        using var staticCopyReach = StaticCopyReach.Enter((ProgramModel.Model.ProgramModel)programModel);
        using var closingRelays = UnknownClosingRelays.Enter((ProgramModel.Model.ProgramModel)programModel);
        using var overtaken = OvertakenDefaults.Enter(model);

        if(model.TypeInterner.ConstructedTypes.Count != constructionCount && !DiscoverMonomorphs(model))
        {
            return null;
        }

        using var zeroed = ZeroedFactories.Enter(model);
        ReportForeignConformances();

        PackedCodecEmitter.Prepare(model);
        var files = new GeneratedFiles();
        using var deferral = TypeNames.Defer();

        // A .g.cs file is generated code to MSBuild, compiled with nullable analysis off whatever the
        // project says, where an annotated reference is CS8669 and an unannotated one is oblivious.
        using(TypeNameEmitter.Oblivious())
        {
            EmitStructInitMarker(outputDir, files);
            EmitUnionCarriers(outputDir, files);
            EmitDependentCarriers(outputDir, files);
            EmitMonomorphs(outputDir, files, closures);
            EmitVoidStandIn(outputDir, files);
        }

        var usings = UsingSelection.Of(programModel);

        // Standard's units take the same path as a user's; TypeEmitter.ProducesDeclaration drops what the target supplies.
        foreach(var assembly in programModel.Assemblies)
        {
            if(!assembly.HasMistSource)
            {
                continue;
            }

            var origin = FacadeTypeSelection.OriginOf(assembly);
            foreach(var unit in assembly.CompilationUnits)
            {
                var written = files.Count;
                EmitCompilationUnit(
                    unit, assembly, ReferenceEquals(unit, startup.TopLevelUnit), closures, usings, outputDir, files);
                if(files.Count > written)
                {
                    unitOrigins[files.Last] = origin;
                }
            }
        }

        IntrinsicMemberEmitter.EmitFile((ProgramModel.Model.ProgramModel)programModel, outputDir, files, diagnostics);
        OverloadNames.Emit(outputDir, files);
        initializerAccessors.Emit(outputDir, files);
        RuntimeFiles.Emit(outputDir, files);
        LocaleStartup.EmitFile(options, outputDir, files);
        files.Write(NamesInScope(), clrType, emittedFiles);
        SpikeReport.Plan(model, monomorphs, variadicUses);

        var csprojContent = ProjectFileEmitter.Emit(options, carriesEntryPoint, startup.MainTypeName);
        var csprojPath = Path.Combine(outputDir, $"{options.ProjectName}.csproj");
        File.WriteAllText(csprojPath, csprojContent);

        // Compiling must not follow a failed transpilation: Roslyn would answer with C# errors
        // against generated files, burying the Mist-level cause already in the bag. The pipeline
        // gates Stages 4 and 5 before calling here, so an error at this point is emission's own.
        return diagnostics.HasErrors ? null : startup;
    }

    private void EmitCompilationUnit(
        CompilationUnit unit,
        IAssembly assembly,
        bool emitsStatements,
        ConstraintClosureMap closures,
        UsingSelection usings,
        string outputDir,
        GeneratedFiles files)
    {
        MethodEmitter.ReportReadonlyRefReturns(unit.Types, diagnostics);
        var emittableTypes = WrittenDeclarations(unit);
        var emittableBlocks = unit.Extensions;

        if(emittableTypes.Count == 0 && emittableBlocks.Count == 0 && !emitsStatements)
        {
            return;
        }

        var writer = new CSharpWriter();

        EmitUsings(unit, assembly, usings, writer);

        (int, int)? statements = null;
        if(emitsStatements)
        {
            var start = writer.Length;
            EmitTopLevelStatements(unit, usings, writer);
            statements = (start, writer.Length);
        }

        if(emittableTypes.Count > 0 || emittableBlocks.Count > 0)
        {
            if(emitsStatements)
            {
                writer.WriteBlankLine();
            }

            EmitFileTypes(emittableTypes, emittableBlocks, emitsStatements, closures, writer);
        }

        var fileName = DeriveOutputFileName(unit);
        var pathSegments = new List<string> { outputDir, assembly.Name };
        if(!string.IsNullOrEmpty(unit.RelativePath))
        {
            pathSegments.Add(unit.RelativePath);
        }

        pathSegments.Add(fileName);
        files.Add(files.Vacant(Path.Combine([.. pathSegments])), writer.ToString(), emittableTypes, statements);
    }

    /// <summary>
    /// A variadic family is not emitted where it was written: C# cannot express it once, so
    /// EmitMonomorphs writes one declaration per arity instead and this skips the original -- unless
    /// it is emitted once per instantiation, which closes its packs along with everything else and is
    /// written in its namespace like any other instance.
    /// </summary>
    internal static List<DeclaredType> WrittenDeclarations(CompilationUnit unit)
    {
        return [.. unit.Types
            .Where(TypeEmitter.ProducesDeclaration)
            .Where(type => Monomorph.PacksOf(type).Count == 0 || UnionSpecialization.Specializes(type))];
    }

    /// <summary>
    /// Per program rather than per emitted type: a foreign conformer is never emitted, so a check
    /// placed at its declaration would never run.
    /// </summary>
    private void ReportForeignConformances()
    {
        foreach(var conformance in ((ProgramModel.Model.ProgramModel)programModel).ConformancesList)
        {
            if(conformance.ConformingType.Assembly.HasMistSource)
            {
                continue;
            }

            diagnostics.ReportAtNodeTyped(
                BackendDiagnostics.ForeignConformance,
                conformance.DeclarationNode,
                null,
                DiagnosticSnapshot.Type(conformance.ConformingType),
                DiagnosticSnapshot.Type(conformance.AbstractType));
        }
    }

    private static void EmitStructInitMarker(string outputDir, GeneratedFiles files)
    {
        var writer = new CSharpWriter();
        writer.WriteLine($"namespace {ConstructorConstraintInterfaces.Namespace};");
        writer.WriteBlankLine();
        writer.WriteLine($"public readonly struct {StructAncestorFactory.MarkerTypeName}");
        using(writer.Block())
        {
        }

        writer.WriteBlankLine();
        writer.WriteLine($"public readonly struct {DefaultSynthesis.MarkerTypeName}");
        using(writer.Block())
        {
        }

        files.Add(Path.Combine(outputDir, "__StructInit.g.cs"), writer.ToString());
    }

    private static void EmitUnionCarriers(string outputDir, GeneratedFiles files)
    {
        var writer = new CSharpWriter();
        UnionCarriers.EmitGlobal(writer);
        if(writer.Length > 0)
        {
            files.Add(Path.Combine(outputDir, "__Unions.g.cs"), writer.ToString());
        }
    }

    private IEnumerable<UnionType> ClosedUnions()
    {
        var model = (ProgramModel.Model.ProgramModel)programModel;
        var stored = new StoredUnions(model);
        return model.TypeInterner.UnionTypes.Where(union => !stored.Holds(union) && !OptionalUnion.IsOptional(union) && !IsOpen(union) && UnionCarrierEmitter.IsDeclarable(union) && UnionSpecialization.NamesOnlyCopies(union));
    }

    private static void EmitVoidStandIn(string outputDir, GeneratedFiles files)
    {
        var writer = new CSharpWriter();
        VoidStandIn.Emit(writer);

        files.Add(Path.Combine(outputDir, "__Void.g.cs"), writer.ToString());
    }

    internal static bool IsOpen(IMistType type)
    {
        return TypeParameterReach.Carried(type).Count > 0;
    }

    private NamespaceIndex NamesInScope()
    {
        var index = new NamespaceIndex();
        foreach(var type in programModel.TypesByFQN.Values.OfType<DeclaredType>())
        {
            if(type is { Assembly.Kind: MistAssemblyKind.Ambient, DeclaringType: null })
            {
                index.DeclareType(type.NamespaceName, MistType.StripArity(type.Name));
            }
        }

        foreach(var (namespaceName, typeName) in WellKnownTypeMap.Entries.Keys)
        {
            index.DeclareType(namespaceName, typeName.Split('`')[0]);
        }

        return index;
    }
}