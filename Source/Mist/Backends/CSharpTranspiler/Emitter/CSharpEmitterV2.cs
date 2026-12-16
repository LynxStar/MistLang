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
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Types;
using CompilationUnit = Mist.ProgramModel.Model.CompilationUnit;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal sealed partial class CSharpEmitterV2
{
    private readonly IProgramModel programModel;

    private IReadOnlyList<(MistType Definition, IReadOnlyList<int> Widths)> monomorphs = [];
    private ILookup<MistType, IReadOnlyList<int>>? nestedWidths;
    private VariadicUseRegistry variadicUses = new();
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
        if(Transpile() is not { } startup)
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
        using var graphs = FlowGraphs.Enter((ProgramModel.Model.ProgramModel)programModel);
        if(Startup.Of(programModel, options) is not { } startup)
        {
            return null;
        }

        var carriesEntryPoint = programModel.Assemblies.Any(assembly => assembly.EntryPoints.Count > 0);

        var outputDir = options.OutputDirectory;
        _ = Directory.CreateDirectory(outputDir);

        ContextLowering.Reset();
        LifetimeLowering.Reset();
        IndexerLocations.Reset();
        BorrowMarker.Used = false;
        BorrowedCarrier.UsesOptional = false;
        GenericReadonlyLoan.Used = false;
        NullableLocations.Reset();
        ArrayLowering.Reset();
        ArrayEnumeration.Reset();
        StaticHolders.Reset();
        ClosingWitnesses.Reset();
        TaskCombinators.Reset();
        InvariantCulture.Reset();
        ExchangeLowering.Reset();
        CapturedReceivers.Reset();
        BodyEmitter.ResetTemporaries();
        using var promotion = AsyncPromotion.Enter((ProgramModel.Model.ProgramModel)programModel);
        var closures = ConstraintClosureMap.Build((ProgramModel.Model.ProgramModel)programModel, diagnostics);
        using var supply = IntrinsicSupply.Enter((ProgramModel.Model.ProgramModel)programModel, clrType);
        using var routes = SlotRoutes.Enter((ProgramModel.Model.ProgramModel)programModel);
        using var predicates = SlotPredicates.Enter(refinements);
        using var specialization = UnionSpecialization.Enter((ProgramModel.Model.ProgramModel)programModel, diagnostics);
        if(diagnostics.Admitted.Any(diagnostic => diagnostic.Number == BackendDiagnostics.UnboundedSpecialization.Number))
        {
            return null;
        }

        using var witnesses = ClosingWitnesses.Enter((ProgramModel.Model.ProgramModel)programModel, diagnostics);
        using var bases = SlotBases.Enter((ProgramModel.Model.ProgramModel)programModel);
        using var ceiling = DelegateCeiling.Enter((ProgramModel.Model.ProgramModel)programModel, diagnostics);
        using var fills = NativeSlotFills.Enter((ProgramModel.Model.ProgramModel)programModel);
        if(AsyncMemberUses.Refused((ProgramModel.Model.ProgramModel)programModel, diagnostics))
        {
            return null;
        }

        using var nullability = NativeSlotNullability.Enter((ProgramModel.Model.ProgramModel)programModel);
        using var stamping = StorageStamping.Enter((ProgramModel.Model.ProgramModel)programModel);
        using var demand = CloneDemand.Enter((ProgramModel.Model.ProgramModel)programModel);
        using var carriedOperators = CarriedOperatorUses.Enter();
        using var initializerAccessors = new InitializerAccessors(diagnostics);
        using var anchors = SlotAnchors.Enter([]);
        using var unionNames = UnionCarrierNames.Disambiguating(ClosedUnions());
        using var overloads = OverloadNames.Enter((ProgramModel.Model.ProgramModel)programModel);
        using var staticCopyReach = StaticCopyReach.Enter((ProgramModel.Model.ProgramModel)programModel);

        (monomorphs, variadicUses) = MonomorphSet.Discover((ProgramModel.Model.ProgramModel)programModel);
        nestedWidths = MonomorphEmitter.NestedWidths(monomorphs);

        ReportForeignConformances();

        var files = new GeneratedFiles();
        using var deferral = TypeNames.Defer();

        // A .g.cs file is generated code to MSBuild, compiled with nullable analysis off whatever the
        // project says, where an annotated reference is CS8669 and an unannotated one is oblivious.
        using(TypeNameEmitter.Oblivious())
        {
            EmitConstructorConstraintInterfaces(outputDir, files);
            EmitStructInitMarker(outputDir, files);
            EmitUnionCarriers(outputDir, files);
            EmitDependentCarriers(outputDir, files);
            EmitMonomorphs(outputDir, files, closures);
            EmitVoidStandIn(outputDir, files);
        }

        var usings = UsingSelection.Of(programModel);

        // Standard's compilation units go through the same path as a user's, and what the target
        // already supplies is dropped one declaration at a time by TypeEmitter.ProducesDeclaration:
        // Bootstrap is intrinsic throughout and so emits nothing, IClonable is ordinary Mist and
        // emits as itself.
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

        // A file that declares nothing emittable would produce a .cs holding only usings,
        // which Roslyn accepts but which adds a file to the compilation for no reason.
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
        files.Add(Path.Combine([.. pathSegments]), writer.ToString(), emittableTypes, statements);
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

    /// <summary>
    /// One tag-and-payload carrier struct per distinct non-optional union, top-level in a single
    /// generated file so it is reachable from every emitted namespace. The interner is read
    /// rather than the emitted surface walked, because every union a program mentions passes
    /// through it exactly once -- locals, signatures and casts alike. Optionals never get a
    /// carrier; <see cref="TypeNameEmitter"/> lowers them to Nullable or the bare type.
    /// </summary>
    private void EmitUnionCarriers(string outputDir, GeneratedFiles files)
    {
        var carriers = new SortedDictionary<string, UnionType>(StringComparer.Ordinal);

        // A union over a type parameter is never a runtime type: only its closed substitutions are,
        // and each of those is interned and carried on its own.
        foreach(var union in ClosedUnions())
        {
            carriers[UnionCarrierNames.CarrierName(union)] = union;
        }

        if(carriers.Count == 0)
        {
            return;
        }

        var writer = new CSharpWriter();
        var first = true;

        foreach(var (name, union) in carriers)
        {
            if(!first)
            {
                writer.WriteBlankLine();
            }

            first = false;
            UnionCarrierEmitter.Emit(name, union, carriers, writer);
        }

        files.Add(Path.Combine(outputDir, "__Unions.g.cs"), writer.ToString());
    }

    private IEnumerable<UnionType> ClosedUnions()
    {
        var interner = ((ProgramModel.Model.ProgramModel)programModel).TypeInterner;
        return interner.UnionTypes.Where(union => !OptionalUnion.IsOptional(union) && !IsOpen(union));
    }

    /// <summary>
    /// Every interned value of a declared kind gets a carrier, more than are reachable: a spare one
    /// is an unreferenced struct while a missing one fails the build of generated code, and the uses
    /// are split between constructed types and method call sites.
    /// </summary>
    private void EmitDependentCarriers(string outputDir, GeneratedFiles files)
    {
        var interner = ((ProgramModel.Model.ProgramModel)programModel).TypeInterner;
        var kinds = new SortedSet<DependentKind>();

        foreach(var parameter in DependentParameters())
        {
            if(parameter is { IsDependent: true, IsPack: false, Domain: { } declared }
                && DependentDomains.Primitive(declared) is { } primitive
                && DependentDomains.KindOf(primitive) is { } kind
                && DependentCarrierNames.Witness(kind) is not null)
            {
                _ = kinds.Add(kind);
            }
        }

        if(kinds.Count == 0)
        {
            return;
        }

        var carriers = new SortedDictionary<string, (DependentKind Kind, object Value)>(StringComparer.Ordinal);

        foreach(var lifted in interner.LiftedTypes)
        {
            if(DependentDomains.KindOfValue(lifted.Value) is { } kind
                && kinds.Contains(kind)
                && DependentCarrierNames.Carrier(lifted.Value) is { } name)
            {
                carriers[name] = (kind, lifted.Value);
                SlotAnchors.Declare(name);
            }
        }

        var writer = new CSharpWriter();

        foreach(var kind in kinds)
        {
            writer.WriteLine(
                $"public interface {DependentCarrierNames.Witness(kind)} {{ static abstract {DependentCarrierNames.WitnessType(kind)} Value {{ get; }} }}");
        }

        foreach(var (name, carrier) in carriers)
        {
            writer.WriteBlankLine();
            writer.WriteLine(
                $"public readonly struct {name} : {DependentCarrierNames.Witness(carrier.Kind)} "
                + $"{{ public static {DependentCarrierNames.WitnessType(carrier.Kind)} Value => {DependentCarrierNames.Literal(carrier.Value)}; }}");
        }

        files.Add(Path.Combine(outputDir, "__DependentValues.g.cs"), writer.ToString());
    }

    private IEnumerable<TypeParameter> DependentParameters()
    {
        foreach(var type in ((ProgramModel.Model.ProgramModel)programModel).TypesByFQN.Values)
        {
            if(type is IHasTypeParameters generic)
            {
                foreach(var parameter in generic.TypeParametersList)
                {
                    yield return parameter;
                }
            }

            if(type is MemberType memberType)
            {
                foreach(var method in memberType.MethodsList)
                {
                    foreach(var parameter in method.TypeParametersList)
                    {
                        yield return parameter;
                    }
                }
            }
        }
    }

    private void EmitMonomorphs(string outputDir, GeneratedFiles files, ConstraintClosureMap closures)
    {
        var writer = new CSharpWriter();

        if(!MonomorphEmitter.Emit(monomorphs, closures, variadicUses, writer, diagnostics, nestedWidths))
        {
            return;
        }

        files.Add(Path.Combine(outputDir, "__Variadics.g.cs"), writer.ToString(),
            [.. monomorphs.Select(monomorph => monomorph.Definition).Where(definition => definition.DeclaringType is null)]);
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

    /// <summary>
    /// One interface per distinct parameterized constructor constraint signature, in its own file
    /// because the declaration that constrains and the type that closes may sit in any namespace and
    /// each emitted file carries only its own unit's usings.
    /// <para>
    /// Collected from the CONSTRAINTS rather than from what closes them, because a <c>where</c> clause
    /// names the interface whether or not the generic is ever instantiated.
    /// </para>
    /// </summary>
    private void EmitConstructorConstraintInterfaces(string outputDir, GeneratedFiles files)
    {
        var signatures = new Dictionary<string, IReadOnlyList<IMistType>>(StringComparer.Ordinal);

        foreach(var type in EmittableTypes())
        {
            foreach(var parameter in type.TypeParametersList)
            {
                Collect(parameter, signatures);
            }

            foreach(var method in type.MethodsList)
            {
                foreach(var parameter in method.TypeParametersList)
                {
                    Collect(parameter, signatures);
                }
            }
        }

        foreach(var method in EmittableBlocks().SelectMany(block => block.MethodsList))
        {
            foreach(var parameter in method.TypeParametersList)
            {
                Collect(parameter, signatures);
            }
        }

        if(signatures.Count == 0)
        {
            return;
        }

        var writer = new CSharpWriter();
        writer.WriteLine($"namespace {ConstructorConstraintInterfaces.Namespace};");
        writer.WriteBlankLine();

        var first = true;
        foreach(var (name, signature) in signatures.OrderBy(entry => entry.Key, StringComparer.Ordinal))
        {
            if(!first)
            {
                writer.WriteBlankLine();
            }

            first = false;
            writer.WriteLine($"public interface {name}<{ConstructorConstraintInterfaces.TypeParameters(signature)}>");
            using(writer.Block())
            {
                var parameters = ConstructorConstraintInterfaces.DeclaredParameters(signature);
                writer.WriteLine(
                    $"static abstract T {ConstructorConstraintInterfaces.MemberName}({parameters});");
            }
        }

        files.Add(Path.Combine(outputDir, "__ConstructorConstraints.g.cs"), writer.ToString());
    }

    private static void Collect(TypeParameter parameter, Dictionary<string, IReadOnlyList<IMistType>> signatures)
    {
        foreach(var signature in ConstraintClosureRegistry.Parameterized(parameter))
        {
            signatures[ConstructorConstraintInterfaces.InterfaceName(signature)] = signature;
        }
    }

    private IEnumerable<ExtensionBlock> EmittableBlocks()
    {
        return programModel.Assemblies
            .Where(assembly => assembly.HasMistSource)
            .SelectMany(assembly => assembly.CompilationUnits)
            .SelectMany(unit => unit.Extensions);
    }

    private IEnumerable<MemberType> EmittableTypes()
    {
        foreach(var assembly in programModel.Assemblies)
        {
            if(!assembly.HasMistSource)
            {
                continue;
            }

            foreach(var unit in assembly.CompilationUnits)
            {
                foreach(var type in unit.Types.OfType<MemberType>())
                {
                    yield return type;
                }
            }
        }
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

    /// <summary>
    /// The directives the Mist source wrote, the manifest's global usings included, because they are
    /// what an extension method or a bare ambient name in the body still binds through -- less those
    /// <see cref="UsingSelection"/> finds C# has no namespace for. Nothing is added: a directive the
    /// source did not write could make one of the program's own names ambiguous, so a name the emitter
    /// supplies is shortened only as far as these directives allow (<see cref="TypeNames"/>).
    /// </summary>
    private static void EmitUsings(CompilationUnit unit, IAssembly assembly, UsingSelection usings, CSharpWriter writer)
    {
        foreach(var ns in usings.Directives(unit, assembly))
        {
            writer.WriteLine($"using {IdentifierSpelling.Qualified(ns)};");
        }

        writer.WriteBlankLine();
    }

    private void EmitTopLevelStatements(CompilationUnit unit, UsingSelection usings, CSharpWriter writer)
    {
        var declared = usings.StatementImports(unit);

        foreach(var name in declared)
        {
            writer.WriteLine($"using {IdentifierSpelling.Qualified(name)};");
        }

        if(declared.Count > 0)
        {
            writer.WriteBlankLine();
        }

        if(unit.TopLevelMethod?.Body is not null)
        {
            BodyEmitter.WithCleanupAwaits(true, () => BodyEmitter.EmitBlock(unit.TopLevelMethod.Body, writer, diagnostics));
        }
    }

    /// <summary>
    /// The file-scoped namespace form can be written ONCE and must precede every other member, so it
    /// serves exactly the file that declares one namespace and no top-level statements. Anything else
    /// needs blocks: a second namespace has nowhere to go, and statements already emitted are members
    /// the file-scoped form may not follow.
    /// </summary>
    private void EmitFileTypes(
        List<DeclaredType> types,
        List<ExtensionBlock> blocks,
        bool hasTopLevelStatements,
        ConstraintClosureMap closures,
        CSharpWriter writer)
    {
        var namespaces = types.Select(type => type.NamespaceName)
            .Concat(blocks.Select(block => block.NamespaceName))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        if(namespaces.Count == 1 && !hasTopLevelStatements)
        {
            writer.WriteLine($"namespace {IdentifierSpelling.Qualified(namespaces[0])};");
            writer.WriteBlankLine();
            EmitDeclarations(types, blocks, closures, writer);
            return;
        }

        var first = true;
        foreach(var namespaceName in namespaces)
        {
            if(!first)
            {
                writer.WriteBlankLine();
            }

            first = false;
            writer.WriteLine($"namespace {IdentifierSpelling.Qualified(namespaceName)}");
            using(writer.Block())
            {
                EmitDeclarations(
                    types.Where(type => type.NamespaceName == namespaceName).ToList(),
                    blocks.Where(block => block.NamespaceName == namespaceName).ToList(),
                    closures,
                    writer);
            }
        }
    }

    private void EmitDeclarations(
        IEnumerable<DeclaredType> types,
        IEnumerable<ExtensionBlock> blocks,
        ConstraintClosureMap closures,
        CSharpWriter writer)
    {
        var anyEmitted = false;
        foreach(var type in types)
        {
            if(type is MemberType member && UnionSpecialization.Specializes(member))
            {
                foreach(var instance in UnionSpecialization.InstancesOf(member))
                {
                    using var specializing = TypeEmitter.Specializing(instance);
                    TypeEmitter.Emit(type, closures, variadicUses, writer, diagnostics, ref anyEmitted, nestedWidths);
                }

                continue;
            }

            TypeEmitter.Emit(type, closures, variadicUses, writer, diagnostics, ref anyEmitted, nestedWidths);
        }

        foreach(var block in blocks)
        {
            ExtensionBlockEmitter.Emit(block, writer, diagnostics, ref anyEmitted, variadicUses);
        }
    }

    private static string DeriveOutputFileName(CompilationUnit unit)
    {
        return $"{Path.GetFileNameWithoutExtension(unit.SourcePath)}.cs";
    }
}