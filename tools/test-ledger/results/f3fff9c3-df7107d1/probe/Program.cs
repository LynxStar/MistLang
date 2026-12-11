using System.Collections;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Reflection;
using System.Reflection.PortableExecutable;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Mist.Backends.CSharpTranspiler.AmbientProvider;
using Mist.Common.Diagnostics;
using Mist.Driver;
using Mist.MetadataAudit;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Backend;
using Mist.Tests.InteropFixtures;
using Mist.Tests.InteropFixtures.ConstraintProjection;
using Model = Mist.ProgramModel.Model.ProgramModel;

internal static class Program
{
    private static readonly ConditionalWeakTable<object, Identity> Identities = new();
    private static int identity;
    private static readonly List<object> Measurements = [];
    private static readonly string FixturePath = typeof(TupleSignatures).Assembly.Location;
    private static readonly string RuntimeDirectory = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
    private const BindingFlags DeclaredMembers = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
    private sealed record Identity(int Value);

    private static int Id(object? value)
    {
        return value is null ? 0 : Identities.GetValue(value, _ => new Identity(++identity)).Value;
    }

    private static object FileInput(string path)
    {
        return new { path, bytes = new FileInfo(path).Length, sha256 = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path))) };
    }

    private static string Hash(object value)
    {
        return Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value)));
    }

    private static object TypeInput(Type type)
    {
        return new { name = type.FullName, simpleName = type.Name, namespaceName = type.Namespace, token = type.MetadataToken,
            assembly = type.Assembly.FullName, mvid = type.Module.ModuleVersionId,
            type.IsNested, type.IsVisible, type.IsGenericTypeDefinition, attributes = type.Attributes.ToString(),
            generic = type.IsGenericTypeDefinition ? type.GetGenericArguments().Select(t => new { t.Name,
                attributes = t.GenericParameterAttributes.ToString(), constraints = t.GetGenericParameterConstraints().Select(c => c.ToString()).ToArray() }).ToArray() : [],
            members = type.GetMembers(DeclaredMembers).Select(member => new { member.Name, kind = member.MemberType.ToString(),
                token = member.MetadataToken, signature = member.ToString(), attributes = member.GetCustomAttributesData().Select(a => a.ToString()).ToArray() }).ToArray() };
    }

    private static object InputAssembly(LoadedAssemblyInfo info)
    {
        return new { path = info.FilePath, assembly = info.MetadataAssembly.FullName, identity = Id(info.MetadataAssembly),
            mvid = info.MetadataAssembly.ManifestModule.ModuleVersionId,
            index = info.NamespaceIndex.ToArray(), exported = info.MetadataAssembly.GetExportedTypes().Select(TypeInput).ToArray() };
    }

    private static Model FreshModel()
    {
        var model = new Model();
        AmbientProviderTestHelper.RegisterStandardTypes(model);
        return model;
    }

    private static object? Shape(object? value, int depth = 0)
    {
        if(value is null || value is string || value.GetType().IsPrimitive || value is decimal)
        {
            return value;
        }

        if(value.GetType().IsEnum)
        {
            return value.ToString();
        }

        if(value is IMistType type)
        {
            return new { kind = value.GetType().Name, name = type.FullyQualifiedName };
        }

        if(depth > 7)
        {
            return value.GetType().Name;
        }

        if(value is IEnumerable enumerable)
        {
            return enumerable.Cast<object?>().Select(v => Shape(v, depth + 1)).ToArray();
        }

        return value.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.GetIndexParameters().Length == 0 && p.Name is not ("Scope" or "DeclarationNode" or "Body" or "DeclaringMethod" or "DeclaringType" or "SourceDeclaration" or "ClosedBlock" or "DeclaringBlock" or "BlockClosing"))
            .OrderBy(p => p.Name).ToDictionary(p => p.Name, p => Shape(p.GetValue(value), depth + 1));
    }

    private static object TypeOutput(IMistType value)
    {
        return new { name = value.FullyQualifiedName, kind = value.GetType().Name,
            nested = value.NestedTypes.Select(t => t.FullyQualifiedName).ToArray(),
            clrName = value is DeclaredType declared ? declared.ClrMetadataName : null,
            bases = value is MemberType bases ? bases.BaseAbstractTypes.Select(t => t.FullyQualifiedName).ToArray() : [],
            baseType = value is ConcreteType concrete ? concrete.BaseType?.FullyQualifiedName : null,
            nativeSlots = value is AbstractType abstractType ? abstractType.NativeSlotOverridesList.Select(s => new { slot = Shape(s.Slot), s.IsAbstract }).ToArray() : [],
            casts = value is ConcreteType castType ? castType.CastOperatorsList.Select(c => Shape(c)).ToArray() : [],
            modifiers = value is MemberType member ? Shape(member.Modifiers) : null,
            generic = value is MemberType generic ? Shape(generic.TypeParametersList.Select(t => new { t.Name, t.Ordinal, constraints = Shape(t.ConstraintsList) }).ToArray()) : null,
            methods = value is MemberType m ? m.MethodsList.Select(method => Shape(method)).ToArray() : [],
            properties = value is MemberType p ? p.PropertiesList.Select(property => Shape(property)).ToArray() : [],
            indexers = value is MemberType i ? i.IndexersList.Select(indexer => Shape(indexer)).ToArray() : [],
            operators = value is MemberType o ? o.OperatorsList.Select(op => Shape(op)).ToArray() : [],
            withheld = value is MemberType w ? Shape(w.WithheldMembers) : null,
            fields = value is ConcreteType c ? c.FieldsList.Select(field => Shape(field)).ToArray() : [],
            constructors = value is ConcreteType cc ? cc.ConstructorsList.Select(ctor => Shape(ctor)).ToArray() : [] };
    }

    private static object[] ModelOutput(Model model)
    {
        return model.TypesByFQN.OrderBy(pair => pair.Key).Select(pair => TypeOutput(pair.Value)).ToArray();
    }

    private static object[] Diagnostics(DiagnosticBag diagnostics)
    {
        return diagnostics.ToImmutableArray().Select(d => (object)new { number = d.Number.ToString(), severity = d.Severity.ToString(), d.Message }).ToArray();
    }

    private static object? Private(object value, string field)
    {
        return value.GetType().GetField(field, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(value);
    }

    private static void Measure(string name, Func<(Action Operation, Action Dispose)> prepare)
    {
        for(var sample = -1; sample < 5; sample++)
        {
            var (operation, dispose) = prepare();
            var gc = Enumerable.Range(0, 3).Select(GC.CollectionCount).ToArray();
            var thread = Environment.CurrentManagedThreadId;
            var startBytes = GC.GetAllocatedBytesForCurrentThread();
            var start = Stopwatch.GetTimestamp();
            operation();
            var ticks = Stopwatch.GetTimestamp() - start;
            var bytes = GC.GetAllocatedBytesForCurrentThread() - startBytes;
            var collections = Enumerable.Range(0, 3).Select(i => GC.CollectionCount(i) - gc[i]).ToArray();
            dispose();
            Measurements.Add(new { name, sample, warmup = sample < 0, thread, bytes, ticks, collections });
        }
    }

    private static object CaptureProvider(string label, params string[] paths)
    {
        var model = FreshModel();
        var diagnostics = new DiagnosticBag();
        using var provider = AmbientProviderTestHelper.ProviderOver(diagnostics, paths);
        var loaded = provider.LoadedAssemblies.Select(InputAssembly).ToArray();
        var before = ModelOutput(model);
        var priorResolver = Private(provider, "resolver");
        string coldMemberResult;
        try
        {
            _ = provider.Judge(typeof(SimpleClass).GetMethod(nameof(SimpleClass.GetValue))!, new ClassType("Cold", "Probe", null, null, null), out _);
            coldMemberResult = "unexpected-success";
        }
        catch(InvalidOperationException exception)
        {
            coldMemberResult = exception.Message;
        }

        Assert.StartsWith("ICE:", coldMemberResult);
        provider.BuildAndRegister(model);
        var output = ModelOutput(model);
        return new { label, paths, loaded, before, output, outputHash = Hash(output),
            diagnostics = Diagnostics(diagnostics), model = Id(model), interner = Id(model.TypeInterner),
            provider = Id(provider), context = Id(Private(provider, "metadataContext")), resolver = Id(Private(provider, "resolver")),
            tupleReaders = TupleReaderState(provider), unbuiltResolverIsNull = priorResolver is null, coldMemberResult,
            aliasIsOwnStandard = ReferenceEquals(provider.ProjectionOf(provider.LoadedAssemblies[0].MetadataAssembly.GetType("System.Int32") ?? typeof(int)), model.TypesByFQN["Standard.Int32"]) };
    }

    private static object[] DirectCaptures()
    {
        var types = new[] { typeof(Dependent<>), typeof(Derived), typeof(IInherited), typeof(Direct<>.Child.Grandchild),
            typeof(Nested<>), typeof(HiddenDelegate<>), typeof(Consumer), typeof(IMarker<>), typeof(IDeep<>) };
        var captures = new List<object>();
        foreach(var metadata in new[] { false, true })
        {
            using var loadContext = AmbientProviderTestHelper.RuntimeResolvingContext(FixturePath);
            var assembly = metadata ? loadContext.LoadFromAssemblyPath(FixturePath) : typeof(Consumer).Assembly;
            foreach(var reverse in new[] { false, true })
            {
                var input = types.Select(type => assembly.GetType(type.FullName!, true)!).ToArray();
                var context = new ConstraintProjectionTestContext(reverse ? input.Reverse().ToArray() : input);
                var before = context.ClrTypes.Select(pair => TypeInput(pair.Value)).ToArray();
                var beforeNames = context.Shells.Keys.ToArray();
                context.Project();
                var output = context.Shells.OrderBy(pair => pair.Key).Select(pair => TypeOutput(pair.Value)).ToArray();
                captures.Add(new { metadata, reverse, inputs = before, beforeNames, output, outputHash = Hash(output),
                    survivors = context.Shells.Keys.ToArray(), diagnostics = Diagnostics(context.Diagnostics),
                    model = Id(context.Model), interner = Id(context.Model.TypeInterner), resolver = Id(context.Resolver),
                    aliases = context.Aliases.Keys.ToArray() });
                Assert.False(context.Shells.ContainsKey(AmbientTypeResolver.BuildFQN(typeof(Direct<>))));
                Assert.Empty(context.Diagnostics.ToImmutableArray());
                Assert.Equal([nameof(Consumer.Valid)], ((MemberType)context.Shells[AmbientTypeResolver.BuildFQN(typeof(Consumer))]).MethodsList.Select(m => m.Name));
            }
        }

        return captures.ToArray();
    }

    private static object TupleReaderState(AmbientTypeProviderV2 provider)
    {
        if(Private(provider, "resolver") is not AmbientTypeResolver resolver)
        {
            return new { images = Array.Empty<object>(), paths = Array.Empty<string>() };
        }

        var rows = resolver.TupleNames;
        var images = ((IEnumerable)Private(rows, "images")!).Cast<PEReader>().Select(image => (object)new { identity = Id(image), bytes = image.GetMetadata().Length }).ToArray();
        var readers = (IDictionary)Private(rows, "readers")!;
        return new { images, paths = readers.Keys.Cast<string>().ToArray() };
    }

    private static object LifetimeControl()
    {
        var ma = FreshModel();
        var mb = FreshModel();
        var pa = AmbientProviderTestHelper.ProviderOver(new DiagnosticBag(), FixturePath);
        using var pb = AmbientProviderTestHelper.ProviderOver(new DiagnosticBag(), FixturePath);
        pa.BuildAndRegister(ma);
        pb.BuildAndRegister(mb);
        var ca = pa.FindClrType(typeof(SimpleClass).FullName!)!;
        var cb = pb.FindClrType(typeof(SimpleClass).FullName!)!;
        var a = (MemberType)pa.ProjectionOf(ca)!;
        var b = (MemberType)pb.ProjectionOf(cb)!;
        var closedA = ma.TypeInterner.GetOrCreateConstructedType(ma.TypesByFQN["Standard.List<>"], [ma.TypesByFQN["Standard.Int32"]]);
        var closedB = mb.TypeInterner.GetOrCreateConstructedType(mb.TypesByFQN["Standard.List<>"], [mb.TypesByFQN["Standard.Int32"]]);
        var ownInternerStable = ReferenceEquals(closedA, ma.TypeInterner.GetOrCreateConstructedType(ma.TypesByFQN["Standard.List<>"], [ma.TypesByFQN["Standard.Int32"]]));
        Assert.True(ownInternerStable);
        Assert.NotSame(closedA, closedB);
        var beforeB = Hash(ModelOutput(mb));
        var equalOutputs = Hash(ModelOutput(ma)) == beforeB;
        a.MethodsList.Clear();
        var isolatedMutation = Hash(ModelOutput(mb)) == beforeB;
        var tupleReadersBefore = TupleReaderState(pa);
        pa.Dispose();
        var tupleReadersAfter = TupleReaderState(pa);
        string disposedResult;
        try
        {
            _ = ca.Assembly.GetTypes();
            disposedResult = "readable";
        }
        catch(Exception exception)
        {
            disposedResult = exception.GetType().Name;
        }

        var bStillValid = pb.FindClrType(typeof(SimpleClass).FullName!) == cb && b.MethodsList.Count > 0;
        Assert.True(equalOutputs && isolatedMutation && bStillValid);
        Assert.NotSame(ca, cb);
        Assert.NotSame(a, b);
        Assert.NotSame(ma.TypeInterner, mb.TypeInterner);
        Assert.NotSame(Private(pa, "metadataContext"), Private(pb, "metadataContext"));
        Assert.NotSame(Private(pa, "resolver"), Private(pb, "resolver"));
        return new { tupleReadersBefore, tupleReadersAfter, equalOutputs, isolatedMutation, bStillValid, disposedResult, ownInternerStable, differentConstructedType = !ReferenceEquals(closedA, closedB), differentScope = !ReferenceEquals(a.Scope, b.Scope),
            differentClrIdentity = !ReferenceEquals(ca, cb), differentProjectionIdentity = !ReferenceEquals(a, b),
            differentInterner = !ReferenceEquals(ma.TypeInterner, mb.TypeInterner),
            differentContext = !ReferenceEquals(Private(pa, "metadataContext"), Private(pb, "metadataContext")),
            differentResolver = !ReferenceEquals(Private(pa, "resolver"), Private(pb, "resolver")) };
    }

    private static object FactoryControls()
    {
        using var omitted = AmbientTypeProviderV2Factory.CreateOver([FixturePath], [RuntimeDirectory], [typeof(Consumer).Assembly.GetName().Name!], new DiagnosticBag());
        using var resolverOnly = AmbientTypeProviderV2Factory.CreateOver([], [RuntimeDirectory, Path.GetDirectoryName(FixturePath)!], [], new DiagnosticBag());
        var diagnostics = new DiagnosticBag();
        using var missing = AmbientTypeProviderV2Factory.CreateOver([Path.Combine(Path.GetDirectoryName(FixturePath)!, "missing-metadata.dll")], [RuntimeDirectory], [], diagnostics);
        Assert.Empty(omitted.LoadedAssemblies);
        Assert.Empty(resolverOnly.LoadedAssemblies);
        Assert.Empty(missing.LoadedAssemblies);
        Assert.Single(diagnostics.ToImmutableArray());
        return new { unregisteredCount = omitted.LoadedAssemblies.Length, resolverOnlyCount = resolverOnly.LoadedAssemblies.Length,
            missingCount = missing.LoadedAssemblies.Length, diagnostics = Diagnostics(diagnostics) };
    }

    public static void Main(string[] args)
    {
        var runtimePaths = Directory.GetFiles(RuntimeDirectory, "*.dll");
        var sdk = SdkDiscovery.FindReferenceAssemblyPath("net10.0", new DiagnosticBag())!;
        var sdkPaths = Directory.GetFiles(sdk, "*.dll");
        var factoryMerge = typeof(AmbientTypeProviderV2Factory).GetMethod("ResolveSdkAndAdditionalPaths", BindingFlags.NonPublic | BindingFlags.Static)!;
        var merged = (ImmutableArray<string>)factoryMerge.Invoke(null, ["net10.0", ImmutableArray.Create(FixturePath, FixturePath), new DiagnosticBag()])!;
        var providerCaptures = new[] { CaptureProvider("fixture-A", FixturePath), CaptureProvider("fixture-B", FixturePath),
            CaptureProvider("fixture-linq", FixturePath, typeof(Enumerable).Assembly.Location) };
        var referenceToolControls = new[]
        {
            CaptureProvider("runtime-console", typeof(Console).Assembly.Location),
            CaptureProvider("reference-console-runtime-resolver", Path.Combine(sdk, "System.Console.dll")),
        };
        var directCaptures = DirectCaptures();
        var lifetime = LifetimeControl();
        var factoryControls = FactoryControls();
        var lookupPaths = new[] { typeof(object).Assembly.Location, typeof(Console).Assembly.Location, typeof(System.Text.RegularExpressions.Regex).Assembly.Location };
        object lookupOnly;
        using(var lookup = AmbientProviderTestHelper.ProviderOver(new DiagnosticBag(), lookupPaths))
        {
            lookupOnly = new { paths = lookupPaths, assemblies = lookup.LoadedAssemblies.Select(a => new { a.MetadataAssembly.FullName,
                namespaces = a.NamespaceIndex.Count, exportedTypes = a.NamespaceIndex.Sum(pair => pair.Value.Count) }).ToArray(),
                resolverIsNull = Private(lookup, "resolver") is null, found = lookup.FindClrType("System.Int32") is not null };
        }

        Measure("empty-control", () => (() => { }, () => { }));
        Measure("prepare-model", () => (() => { _ = FreshModel(); }, () => { }));
        Measure("prepare-runtime-resolver", () =>
        {
            MetadataLoadContext? context = null;
            return (() => context = AmbientProviderTestHelper.RuntimeResolvingContext(FixturePath), () => context?.Dispose());
        });
        foreach(var (name, paths) in new[] { ("fixture", new[] { FixturePath }), ("lookup-three", lookupPaths) })
        {
            Measure("load-" + name, () =>
            {
                AmbientTypeProviderV2? provider = null;
                return (() => provider = AmbientProviderTestHelper.ProviderOver(new DiagnosticBag(), paths), () => provider?.Dispose());
            });
        }

        Measure("create-over-fixture", () =>
        {
            AmbientTypeProviderV2? provider = null;
            return (() => provider = AmbientTypeProviderV2Factory.CreateOver([FixturePath], [RuntimeDirectory], [], new DiagnosticBag()), () => provider?.Dispose());
        });
        foreach(var (name, paths) in new[] { ("empty", Array.Empty<string>()), ("fixture", new[] { FixturePath }), ("fixture-linq", new[] { FixturePath, typeof(Enumerable).Assembly.Location }) })
        {
            Measure("build-" + name, () =>
            {
                var provider = AmbientProviderTestHelper.ProviderOver(new DiagnosticBag(), paths);
                var model = FreshModel();
                return (() => provider.BuildAndRegister(model), provider.Dispose);
            });
        }

        Measure("direct-project", () =>
        {
            var context = new ConstraintProjectionTestContext(typeof(Dependent<>), typeof(Consumer), typeof(IMarker<>), typeof(IDeep<>));
            return (context.Project, () => { });
        });
        Measure("snapshot-observer", () =>
        {
            var model = FreshModel();
            return (() => { _ = ModelOutput(model); }, () => { });
        });
        Measure("constructor-count-observer", () =>
        {
            var provider = AmbientProviderTestHelper.ProviderOver(new DiagnosticBag(), FixturePath);
            return (() => { _ = PhaseObserver.Record("construct", new { provider = PhaseObserver.Id(provider), context = PhaseObserver.Id(Private(provider, "metadataContext")), assemblies = provider.LoadedAssemblies.Select(PhaseObserver.AssemblyInput).ToArray() }); }, provider.Dispose);
        });
        Measure("direct-count-observer", () =>
        {
            var context = new ConstraintProjectionTestContext(typeof(Dependent<>), typeof(Consumer), typeof(IMarker<>), typeof(IDeep<>));
            return (() =>
            {
                using var observation = PhaseObserver.Begin("project", new { resolver = PhaseObserver.Id(context.Resolver),
                    shells = context.Shells.Select(pair => new { key = pair.Key, identity = PhaseObserver.Id(pair.Value) }).ToArray(),
                    types = context.ClrTypes.Select(pair => new { key = pair.Key, type = pair.Value.FullName, assembly = pair.Value.Assembly.FullName, mvid = pair.Value.Module.ModuleVersionId, token = pair.Value.MetadataToken }).ToArray(),
                    aliases = context.Aliases.Select(pair => new { key = pair.Key, identity = PhaseObserver.Id(pair.Value) }).ToArray() });
            }, () => { });
        });
        Measure("observer-serialization-and-file", () =>
        {
            var events = ((IEnumerable)typeof(PhaseObserver).GetField("Events", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!).Cast<object>().ToArray();
            return (() => File.WriteAllText(args[0] + ".observer-control", JsonSerializer.Serialize(events, new JsonSerializerOptions { TypeInfoResolver = new DefaultJsonTypeInfoResolver() })), () => { });
        });
        var result = new { schema = "metadata-owner-v1", ownerThread = Environment.CurrentManagedThreadId,
            stopwatchFrequency = Stopwatch.Frequency, framework = RuntimeInformation.FrameworkDescription,
            os = RuntimeInformation.OSDescription, architecture = RuntimeInformation.ProcessArchitecture.ToString(),
            serverGc = System.Runtime.GCSettings.IsServerGC, runtime = RuntimeDirectory, sdk,
            runtimeInputs = runtimePaths.Select(FileInput).ToArray(), sdkInputs = sdkPaths.Select(FileInput).ToArray(),
            fixtureInputs = new[] { FixturePath, typeof(Enumerable).Assembly.Location }.Select(FileInput).ToArray(),
            sdkMergedWithDuplicateFixture = merged.ToArray(), providerCaptures, referenceToolControls, directCaptures, lifetime, factoryControls, lookupOnly,
            measurements = Measurements };
        File.WriteAllText(args[0], JsonSerializer.Serialize(result));
        Console.WriteLine($"Owner probe: {providerCaptures.Length} provider captures, {directCaptures.Length} direct captures, {Measurements.Count} samples");
    }
}
