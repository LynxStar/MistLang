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
        using var profile = EmissionProfile.Start();
        if(EmissionProfile.Measure("Transpile", Transpile) is not { } startup)
        {
            return new CompilerResult(false, null, diagnostics.ToImmutableArray());
        }

        var binDir = options.BinDirectory;
        _ = Directory.CreateDirectory(binDir);

        var origins = EmissionProfile.Measure("FacadeTypeSelection.Origins", () => FacadeTypeSelection.Origins(emittedFiles, unitOrigins));
        var compileResult = EmissionProfile.Measure("C# compile", () => CSharpCompilationDriver.Compile(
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
            declarationOrigins: origins,
            frameworkReferences: options.FrameworkReferences,
            runtimeIdentifiers: runtimeIdentifiers,
            runtimeAssets: runtimeAssets));
        profile?.Sources(emittedFiles, Path.Combine(options.OutputDirectory, $"{options.ProjectName}.csproj"));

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
        using var emission = EmissionProfile.Measure("EmissionDiagnostics.Enter", () => EmissionDiagnostics.Enter(diagnostics));
        using var viewedBodies = EmissionProfile.Measure("ViewedBodies.Enter", () => ViewedBodies.Enter((ProgramModel.Model.ProgramModel)programModel));
        using var staticDefaults = EmissionProfile.Measure("StaticDefaults.Enter", () => StaticDefaults.Enter((ProgramModel.Model.ProgramModel)programModel));
        using var graphs = EmissionProfile.Measure("FlowGraphs.Enter", () => FlowGraphs.Enter((ProgramModel.Model.ProgramModel)programModel));
        if(EmissionProfile.Measure("Startup.Of", () => Startup.Of(programModel, options)) is not { } startup)
        {
            return null;
        }

        EmissionProfile.Measure("FlowGraphs.Shared.PublishConstructors", () => FlowGraphs.Shared.PublishConstructors((ProgramModel.Model.ProgramModel)programModel));
        var carriesEntryPoint = EmissionProfile.Measure("Find entry point declarations", () => programModel.Assemblies.Any(assembly => assembly.EntryPoints.Count > 0));

        var outputDir = options.OutputDirectory;
        _ = Directory.CreateDirectory(outputDir);

        EmissionProfile.Measure("ContextLowering.Reset", ContextLowering.Reset);
        EmissionProfile.Measure("LifetimeLowering.Reset", LifetimeLowering.Reset);
        EmissionProfile.Measure("IndexerLocations.Reset", IndexerLocations.Reset);
        using var initializerConstructors = EmissionProfile.Measure("InitializerConstructors.Enter", () => InitializerConstructors.Enter(diagnostics));
        EmissionProfile.Measure("InitializerWrites.Reset", InitializerWrites.Reset);
        EmissionProfile.Measure("PackedEmitter.Reset", PackedEmitter.Reset);
        EmissionProfile.Measure("ConstructorConstraintInterfaces.Reset", ConstructorConstraintInterfaces.Reset);
        EmissionProfile.Measure("BorrowMarker.Used reset", () =>
        {
            BorrowMarker.Used = false;
        });
        EmissionProfile.Measure("UnknownEntries.Used reset", () =>
        {
            UnknownEntries.Used = false;
        });
        EmissionProfile.Measure("UnknownReturns.Used reset", () =>
        {
            UnknownReturns.Used = false;
        });
        EmissionProfile.Measure("BorrowedCarrier.UsesOptional reset", () =>
        {
            BorrowedCarrier.UsesOptional = false;
        });
        EmissionProfile.Measure("AsyncLoanRuntime.Used reset", () =>
        {
            AsyncLoanRuntime.Used = false;
        });
        EmissionProfile.Measure("GenericReadonlyLoan.Used reset", () =>
        {
            GenericReadonlyLoan.Used = false;
        });
        EmissionProfile.Measure("NullableLocations.Reset", NullableLocations.Reset);
        EmissionProfile.Measure("ArrayLowering.Reset", ArrayLowering.Reset);
        EmissionProfile.Measure("HeldFactories.Reset", HeldFactories.Reset);
        EmissionProfile.Measure("ArrayEnumeration.Reset", ArrayEnumeration.Reset);
        EmissionProfile.Measure("StaticHolders.Reset", StaticHolders.Reset);
        EmissionProfile.Measure("ClosingWitnesses.Reset", ClosingWitnesses.Reset);
        EmissionProfile.Measure("TaskCombinators.Reset", TaskCombinators.Reset);
        EmissionProfile.Measure("InvariantCulture.Reset", InvariantCulture.Reset);
        EmissionProfile.Measure("ClrExceptionKeys.Reset", ClrExceptionKeys.Reset);
        EmissionProfile.Measure("ExchangeLowering.Reset", ExchangeLowering.Reset);
        EmissionProfile.Measure("StoredLists.Reset", StoredLists.Reset);
        EmissionProfile.Measure("FlagChanges.Reset", FlagChanges.Reset);
        EmissionProfile.Measure("ClrOutEnums.Reset", ClrOutEnums.Reset);
        using var construction = EmissionProfile.Measure("ConstructionLowering.Enter", ConstructionLowering.Enter);
        EmissionProfile.Measure("CapturedReceivers.Reset", CapturedReceivers.Reset);
        EmissionProfile.Measure("UnknownClosings.Reset", UnknownClosings.Reset);
        EmissionProfile.Measure("BodyEmitter.ResetTemporaries", BodyEmitter.ResetTemporaries);
        using var namedDefaults = EmissionProfile.Measure("NamedDefaults.Enter", () => NamedDefaults.Enter(EmittedSources.Bodies((ProgramModel.Model.ProgramModel)programModel)));
        using var replaced = EmissionProfile.Measure("ReplacedProperties.Enter", () => ReplacedProperties.Enter((ProgramModel.Model.ProgramModel)programModel));
        using var promotion = EmissionProfile.Measure("AsyncPromotion.Enter", () => AsyncPromotion.Enter((ProgramModel.Model.ProgramModel)programModel));
        using var readonlySetters = EmissionProfile.Measure("ReadonlySetters.Enter", () => ReadonlySetters.Enter((ProgramModel.Model.ProgramModel)programModel));
        var closures = EmissionProfile.Measure("ConstraintClosureMap.Build", () => ConstraintClosureMap.Build((ProgramModel.Model.ProgramModel)programModel, diagnostics));
        using var supply = EmissionProfile.Measure("IntrinsicSupply.Enter", () => IntrinsicSupply.Enter((ProgramModel.Model.ProgramModel)programModel, clrType));
        using var routes = EmissionProfile.Measure("SlotRoutes.Enter", () => SlotRoutes.Enter((ProgramModel.Model.ProgramModel)programModel));
        using var properties = EmissionProfile.Measure("ClosingProperties.Enter", () => ClosingProperties.Enter((ProgramModel.Model.ProgramModel)programModel));
        using var predicates = EmissionProfile.Measure("SlotPredicates.Enter", () => SlotPredicates.Enter(refinements));
        var model = (ProgramModel.Model.ProgramModel)programModel;
        using var enumAttributes = EmissionProfile.Measure("EnumAttributes.Enter", () => EnumAttributes.Enter(model));
        using var classBounds = EmissionProfile.Measure("ClassBounds.Enter", () => ClassBounds.Enter(model));
        using var enumObjects = EmissionProfile.Measure("EnumObjects.Enter", () => EnumObjects.Enter(model));
        var constructionCount = model.TypeInterner.ConstructedTypes.Count;

        // A growing width can keep union specialization from finishing its own instance discovery.
        if(!EmissionProfile.Measure("DiscoverMonomorphs", () => DiscoverMonomorphs(model)))
        {
            return null;
        }

        using var copyReach = EmissionProfile.Measure("CopyReach.Enter", () => CopyReach.Enter(model, monomorphs.Select(monomorph => monomorph.Definition)));
        using var viewAccess = EmissionProfile.Measure("UnknownViewAccess.Enter", () => UnknownViewAccess.Enter(model));
        using var binding = EmissionProfile.Measure("RuntimeBinding.Enter", () => RuntimeBinding.Enter(model));
        using var slotOptionals = EmissionProfile.Measure("SlotOptionals.Enter", () => SlotOptionals.Enter(model));
        using var copied = EmissionProfile.Measure("SlotBases.Withholding", () => SlotBases.Withholding(SlotBases.Withheld(model)));
        using var erased = EmissionProfile.Measure("SlotBases.Enter (erased)", () => SlotBases.Enter(SlotBases.Erased(model), []));
        using var specialization = EmissionProfile.Measure("SpecializeUnions", () => SpecializeUnions(model));
        if(diagnostics.Admitted.Any(diagnostic => diagnostic.Number == BackendDiagnostics.UnboundedSpecialization.Number))
        {
            return null;
        }

        using var madeClosings = EmissionProfile.Measure("MadeClosings.Enter", () => MadeClosings.Enter(model));
        using var passed = EmissionProfile.Measure("PassedClosings.Enter", () => PassedClosings.Enter(model));
        using var witnesses = EmissionProfile.Measure("ClosingWitnesses.Enter", () => ClosingWitnesses.Enter((ProgramModel.Model.ProgramModel)programModel, diagnostics, closures));
        using var heldUnions = EmissionProfile.Measure("HeldUnions.Enter", () => HeldUnions.Enter(model));
        using var representation = EmissionProfile.Measure("StampRepresentation.Enter", () => StampRepresentation.Enter((ProgramModel.Model.ProgramModel)programModel));
        using var bases = EmissionProfile.Measure("SlotBases.Enter (model)", () => SlotBases.Enter((ProgramModel.Model.ProgramModel)programModel));
        using var receiverSignatures = EmissionProfile.Measure("AsyncReceiverSignatures.Enter", () => AsyncReceiverSignatures.Enter((ProgramModel.Model.ProgramModel)programModel));
        using var ceiling = EmissionProfile.Measure("DelegateCeiling.Enter", () => DelegateCeiling.Enter((ProgramModel.Model.ProgramModel)programModel, diagnostics));
        using var fills = EmissionProfile.Measure("NativeSlotFills.Enter", () => NativeSlotFills.Enter((ProgramModel.Model.ProgramModel)programModel));
        EmissionProfile.Measure("ConstructionLowering.DiscoverCalls", () => ConstructionLowering.DiscoverCalls((ProgramModel.Model.ProgramModel)programModel));
        if(EmissionProfile.Measure("StorageLimits.Refused", () => StorageLimits.Refused(model, diagnostics))
            || EmissionProfile.Measure("AsyncMemberUses.Refused", () => AsyncMemberUses.Refused(model, diagnostics))
            || EmissionProfile.Measure("StackSuspensions.Refused", () => StackSuspensions.Refused(model, diagnostics)))
        {
            return null;
        }

        using var nullability = EmissionProfile.Measure("NativeSlotNullability.Enter", () => NativeSlotNullability.Enter((ProgramModel.Model.ProgramModel)programModel));
        using var stamping = EmissionProfile.Measure("StorageStamping.Enter", () => StorageStamping.Enter((ProgramModel.Model.ProgramModel)programModel));
        using var declared = EmissionProfile.Measure("ErasedArguments.Enter", () => ErasedArguments.Enter(SourceTypes.Of(model)
            .Concat(model.TypesByFQN.Values.OfType<MistType>().Where(type => !type.Assembly.HasMistSource))));
        using var demand = EmissionProfile.Measure("CloneDemand.Enter", () => CloneDemand.Enter((ProgramModel.Model.ProgramModel)programModel));
        using var carriedOperators = EmissionProfile.Measure("CarriedOperatorUses.Enter", CarriedOperatorUses.Enter);
        using var initializerAccessors = EmissionProfile.Measure("InitializerAccessors", () => new InitializerAccessors(diagnostics));
        using var anchors = EmissionProfile.Measure("SlotAnchors.Enter", () => SlotAnchors.Enter([]));
        var unions = EmissionProfile.Measure("ClosedUnions", () => ClosedUnions().ToList());
        using var unionNames = EmissionProfile.Measure("UnionCarrierNames.Disambiguating", () => UnionCarrierNames.Disambiguating(unions));
        using var unionCarriers = EmissionProfile.Measure("UnionCarriers.Enter", () => UnionCarriers.Enter(unions, EmittedSources.Types(model).OfType<ClassType>()));
        using var overloads = EmissionProfile.Measure("OverloadNames.Enter", () => OverloadNames.Enter((ProgramModel.Model.ProgramModel)programModel));
        using var chainGuards = EmissionProfile.Measure("ChainGuards.Enter", () => ChainGuards.Enter(EmittedSources.Types(model).OfType<ConcreteType>()));
        using var staticCopyReach = EmissionProfile.Measure("StaticCopyReach.Enter", () => StaticCopyReach.Enter((ProgramModel.Model.ProgramModel)programModel));
        using var closingRelays = EmissionProfile.Measure("UnknownClosingRelays.Enter", () => UnknownClosingRelays.Enter((ProgramModel.Model.ProgramModel)programModel));
        using var overtaken = EmissionProfile.Measure("OvertakenDefaults.Enter", () => OvertakenDefaults.Enter(model));

        if(model.TypeInterner.ConstructedTypes.Count != constructionCount && !EmissionProfile.Measure("DiscoverMonomorphs", () => DiscoverMonomorphs(model)))
        {
            return null;
        }

        using var zeroed = EmissionProfile.Measure("ZeroedFactories.Enter", () => ZeroedFactories.Enter(model));
        EmissionProfile.Measure("ReportForeignConformances", ReportForeignConformances);

        EmissionProfile.Measure("PackedCodecEmitter.Prepare", () => PackedCodecEmitter.Prepare(model));
        var files = new GeneratedFiles();
        using var deferral = EmissionProfile.Measure("TypeNames.Defer", TypeNames.Defer);

        // A .g.cs file is generated code to MSBuild, compiled with nullable analysis off whatever the
        // project says, where an annotated reference is CS8669 and an unannotated one is oblivious.
        using(EmissionProfile.Measure("TypeNameEmitter.Oblivious", TypeNameEmitter.Oblivious))
        {
            EmissionProfile.Measure("EmitStructInitMarker", () => EmitStructInitMarker(outputDir, files));
            EmissionProfile.Measure("EmitUnionCarriers", () => EmitUnionCarriers(outputDir, files));
            EmissionProfile.Measure("EmitDependentCarriers", () => EmitDependentCarriers(outputDir, files));
            EmissionProfile.Measure("EmitMonomorphs", () => EmitMonomorphs(outputDir, files, closures));
            EmissionProfile.Measure("EmitVoidStandIn", () => EmitVoidStandIn(outputDir, files));
        }

        var usings = EmissionProfile.Measure("UsingSelection.Of", () => UsingSelection.Of(programModel));

        // Standard's units take the same path as a user's; TypeEmitter.ProducesDeclaration drops what the target supplies.
        using(EmissionProfile.Time("Print source declarations and bodies"))
        {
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
        }

        EmissionProfile.Measure("IntrinsicMemberEmitter.EmitFile", () => IntrinsicMemberEmitter.EmitFile((ProgramModel.Model.ProgramModel)programModel, outputDir, files, diagnostics));
        EmissionProfile.Measure("OverloadNames.Emit", () => OverloadNames.Emit(outputDir, files));
        EmissionProfile.Measure("initializerAccessors.Emit", () => initializerAccessors.Emit(outputDir, files));
        EmissionProfile.Measure("RuntimeFiles.Emit", () => RuntimeFiles.Emit(outputDir, files));
        EmissionProfile.Measure("LocaleStartup.EmitFile", () => LocaleStartup.EmitFile(options, outputDir, files));
        EmissionProfile.Measure("files.Write", () => files.Write(NamesInScope(), clrType, emittedFiles));

        var csprojContent = EmissionProfile.Measure("ProjectFileEmitter.Emit", () => ProjectFileEmitter.Emit(options, carriesEntryPoint, startup.MainTypeName));
        var csprojPath = Path.Combine(outputDir, $"{options.ProjectName}.csproj");
        EmissionProfile.Measure("File.WriteAllText", () => File.WriteAllText(csprojPath, csprojContent));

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