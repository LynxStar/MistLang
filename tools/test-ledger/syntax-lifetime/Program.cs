using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;

internal class Program
{
    private static void Main(string[] args)
    {
        using var inputStream = new GZipStream(File.OpenRead(args[0]), CompressionMode.Decompress);
        using var document = JsonDocument.Parse(inputStream);
        var root = document.RootElement;
        var version = typeof(CSharpCompilation).Assembly.GetName().Version!.ToString();
        var output = new Dictionary<string, object?>
        {
            ["schema"] = 1,
            ["roslyn"] = typeof(CSharpCompilation).Assembly.FullName,
            ["runtime"] = System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription,
            ["architecture"] = System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture.ToString(),
            ["serverGC"] = System.Runtime.GCSettings.IsServerGC,
            ["ownerThread"] = Environment.CurrentManagedThreadId
        };
        var compilationOptions = new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary);
        var core = MetadataReference.CreateFromFile(typeof(object).Assembly.Location);
        var selected = root.GetProperty("inputs").EnumerateArray().Where(i => i.GetProperty("roslyn").GetString()!.Contains("Version=" + version + ",")).ToArray();

        SyntaxTree parse(JsonElement input)
        {
            var options = new CSharpParseOptions(Enum.Parse<LanguageVersion>(input.GetProperty("specifiedLanguageVersion").GetString()!),
                Enum.Parse<DocumentationMode>(input.GetProperty("documentationMode").GetString()!),
                Enum.Parse<SourceCodeKind>(input.GetProperty("kind").GetString()!),
                input.GetProperty("symbols").EnumerateArray().Select(s => s.GetString()!));
            if(input.GetProperty("features").GetArrayLength() != 0)
            {
                throw new InvalidOperationException("Explicit feature reconstruction required");
            }

            var encoding = input.GetProperty("encoding").ValueKind == JsonValueKind.Null ? null : Encoding.GetEncoding(input.GetProperty("encoding").GetString()!);
            var text = SourceText.From(input.GetProperty("source").GetString()!, encoding,
                Enum.Parse<SourceHashAlgorithm>(input.GetProperty("checksumAlgorithm").GetString()!));
            return CSharpSyntaxTree.ParseText(text, options, input.GetProperty("FilePath").GetString()!);
        }

        string hash(string value)
        {
            return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
        }

        object[] diagnostics(IEnumerable<Diagnostic> diagnostics)
        {
            return diagnostics.Select(d => (object)new
            {
                d.Id,
                severity = d.Severity.ToString(),
                message = d.GetMessage(System.Globalization.CultureInfo.InvariantCulture),
                treeHash = d.Location.SourceTree is null ? null : hash(d.Location.SourceTree.GetText().ToString()),
                path = d.Location.GetLineSpan().Path,
                start = d.Location.SourceSpan.Start,
                length = d.Location.SourceSpan.Length,
                line = d.Location.GetLineSpan().StartLinePosition.Line,
                column = d.Location.GetLineSpan().StartLinePosition.Character
            }).ToArray();
        }

        object snapshot(SyntaxTree tree)
        {
            var options = (CSharpParseOptions)tree.Options;
            var text = tree.GetText();
            var structure = string.Join("|", tree.GetRoot().DescendantNodesAndTokensAndSelf(descendIntoTrivia: true)
                .Select(n => n.RawKind + ":" + n.SpanStart + ":" + n.Span.Length + ":" + n.IsMissing));
            return new
            {
                sourceHash = hash(text.ToString()),
                structureHash = hash(structure),
                tree.FilePath,
                encoding = text.Encoding?.WebName,
                checksumAlgorithm = text.ChecksumAlgorithm.ToString(),
                checksum = Convert.ToHexStringLower(text.GetChecksum().AsSpan()),
                languageVersion = options.LanguageVersion.ToString(),
                specifiedLanguageVersion = options.SpecifiedLanguageVersion.ToString(),
                documentationMode = options.DocumentationMode.ToString(),
                kind = options.Kind.ToString(),
                symbols = options.PreprocessorSymbolNames.ToArray(),
                features = options.Features.ToArray(),
                diagnostics = diagnostics(tree.GetDiagnostics())
            };
        }

        string json(object? value)
        {
            return JsonSerializer.Serialize(value);
        }

        var replays = new List<object>();
        var allocations = new List<object>();
        var parseAllocations = new List<object>();
        foreach(var input in selected)
        {
            var inputs = input.GetProperty("trees").EnumerateArray().ToArray();
            var references = input.GetProperty("referenceNames").EnumerateArray()
                .Select(n => MetadataReference.CreateFromFile(Assembly.Load(n.GetString()!).Location)).ToArray();
            var calls = new List<SyntaxTree>();
            IEnumerable<SyntaxTree> enumerateTrees()
            {
                foreach(var item in inputs)
                {
                    var tree = parse(item);
                    calls.Add(tree);
                    yield return tree;
                }
            }

            var lazy = CSharpCompilation.Create("Replay", enumerateTrees(), references, compilationOptions);
            var eagerTrees = inputs.Select(parse).ToArray();
            var eager = CSharpCompilation.Create("Replay", eagerTrees, references, compilationOptions);
            var lazySnapshots = lazy.SyntaxTrees.Select(snapshot).ToArray();
            var eagerSnapshots = eager.SyntaxTrees.Select(snapshot).ToArray();
            var lazyDiagnostics = diagnostics(lazy.GetDiagnostics());
            var eagerDiagnostics = diagnostics(eager.GetDiagnostics());
            using var lazyImage = new MemoryStream();
            using var eagerImage = new MemoryStream();
            var lazyEmit = lazy.Emit(lazyImage);
            var eagerEmit = eager.Emit(eagerImage);
            var shared = CSharpCompilation.Create("ReplayFresh", eagerTrees, references, compilationOptions);
            var changed = eagerTrees[0].WithChangedText(SourceText.From("public class Different {}"));
            var after = eager.SyntaxTrees.Select(snapshot).ToArray();
            replays.Add(new
            {
                id = input.GetProperty("id").GetInt32(),
                path = input.GetProperty("path").GetString(),
                parses = calls.Select((t, i) => new { index = i, snapshot = snapshot(t), retained = lazy.SyntaxTrees.Contains(t) }).ToArray(),
                lazy = lazySnapshots,
                eager = eagerSnapshots,
                lazyDiagnostics,
                eagerDiagnostics,
                lazyEmit = new { lazyEmit.Success, diagnostics = diagnostics(lazyEmit.Diagnostics) },
                eagerEmit = new { eagerEmit.Success, diagnostics = diagnostics(eagerEmit.Diagnostics) },
                orderedTreesEqual = json(lazySnapshots) == json(eagerSnapshots),
                diagnosticsEqual = json(lazyDiagnostics) == json(eagerDiagnostics),
                sharedReferencesIdentical = shared.SyntaxTrees.Zip(eagerTrees).All(p => ReferenceEquals(p.First, p.Second)),
                originalUnchanged = json(eagerSnapshots) == json(after),
                changedIsNew = !ReferenceEquals(changed, eagerTrees[0]),
                distinctCompilation = !ReferenceEquals(shared, eager),
                sharedDiagnostics = diagnostics(shared.GetDiagnostics())
            });

            if(!input.GetProperty("path").GetString()!.Contains("GeneratedParserFidelity") &&
               !input.GetProperty("path").GetString()!.Contains("RuleLiteralTokenReuse") &&
               !input.GetProperty("path").GetString()!.Contains("SyntacticPredicate"))
            {
                continue;
            }

            var sourceStrings = inputs.Select(i => i.GetProperty("source").GetString()!).ToArray();
            var lazyOrder = calls.Select(t => Array.IndexOf(sourceStrings, t.GetText().ToString())).ToArray();
            var eagerOrder = Enumerable.Range(0, sourceStrings.Length).ToArray();
            if(lazyOrder.Any(i => i < 0))
            {
                throw new InvalidOperationException("Parse schedule does not resolve");
            }

            SyntaxTree? parseSchedule(int[] order, bool executeParser)
            {
                SyntaxTree? last = null;
                foreach(var index in order)
                {
                    last = executeParser ? CSharpSyntaxTree.ParseText(sourceStrings[index]) : eagerTrees[index];
                }

                return last;
            }

            CSharpCompilation createCompilation(bool materialize)
            {
                var sequence = sourceStrings.Select(source => CSharpSyntaxTree.ParseText(source));
                return CSharpCompilation.Create("Allocation", materialize ? sequence.ToArray() : sequence, references, compilationOptions);
            }

            _ = createCompilation(false);
            _ = createCompilation(true);
            for(var pair = 0; pair < 3; pair++)
            {
                foreach(var arm in pair == 1 ? new[] { true, false } : new[] { false, true })
                {
                    var collections = Enumerable.Range(0, 3).Select(GC.CollectionCount).ToArray();
                    var thread = Environment.CurrentManagedThreadId;
                    var start = GC.GetAllocatedBytesForCurrentThread();
                    var compilation = createCompilation(arm);
                    var bytes = GC.GetAllocatedBytesForCurrentThread() - start;
                    allocations.Add(new
                    {
                        id = input.GetProperty("id").GetInt32(),
                        pair,
                        arm = arm ? "eager" : "lazy",
                        bytes,
                        thread,
                        threadAfter = Environment.CurrentManagedThreadId,
                        collections = Enumerable.Range(0, 3).Select(g => GC.CollectionCount(g) - collections[g]).ToArray(),
                        trees = compilation.SyntaxTrees.Length
                    });

                    var order = arm ? eagerOrder : lazyOrder;
                    foreach(var executeParser in new[] { false, true })
                    {
                        var parseStart = GC.GetAllocatedBytesForCurrentThread();
                        var last = parseSchedule(order, executeParser);
                        var parseBytes = GC.GetAllocatedBytesForCurrentThread() - parseStart;
                        GC.KeepAlive(last);
                        parseAllocations.Add(new
                        {
                            id = input.GetProperty("id").GetInt32(),
                            pair,
                            arm = arm ? "eager" : "lazy",
                            executeParser,
                            bytes = parseBytes,
                            order,
                            thread = Environment.CurrentManagedThreadId
                        });
                    }
                }
            }
        }

        output["replays"] = replays;
        output["allocations"] = allocations;
        output["parseOnlyAllocations"] = parseAllocations;
        var overhead = new List<long>();
        for(var i = 0; i < 10; i++)
        {
            var start = GC.GetAllocatedBytesForCurrentThread();
            overhead.Add(GC.GetAllocatedBytesForCurrentThread() - start);
        }

        output["emptyHarnessBytes"] = overhead;

        var adversaries = new List<object>();
        foreach(var mode in new[] { "stable", "single-use", "stateful", "throw-first", "throw-second", "cancel-second", "null-first", "cancel-parse" })
        {
            foreach(var eager in new[] { false, true })
            {
                var trace = new List<string>();
                var enumeration = 0;
                using var cancellation = new CancellationTokenSource();
                if(mode == "cancel-parse")
                {
                    cancellation.Cancel();
                }

                IEnumerable<SyntaxTree> enumerateAdversary()
                {
                    var run = ++enumeration;
                    trace.Add("enumerate:" + run);
                    try
                    {
                        if((mode == "single-use" && run > 1) || (mode == "throw-second" && run == 2) || mode == "throw-first")
                        {
                            throw new InvalidOperationException("sequence:" + run);
                        }

                        if(mode == "cancel-second" && run == 2)
                        {
                            cancellation.Cancel();
                            cancellation.Token.ThrowIfCancellationRequested();
                        }

                        for(var i = 0; i < 5; i++)
                        {
                            trace.Add("parse:" + run + ":" + i);
                            var source = mode == "null-first" && i == 0 ? null : "public class Item" + i + " { public const int Value = " + (mode == "stateful" ? run : 1) + "; }";
                            yield return CSharpSyntaxTree.ParseText(source!, cancellationToken: cancellation.Token);
                        }
                    }
                    finally
                    {
                        trace.Add("dispose:" + run);
                    }
                }

                object? result = null;
                object? failure = null;
                try
                {
                    trace.Add("before-argument");
                    var trees = eager ? enumerateAdversary().ToArray() : enumerateAdversary();
                    trace.Add("references-argument");
                    trace.Add("create-enter");
                    var compilation = CSharpCompilation.Create("Adversary", trees, [core], compilationOptions);
                    trace.Add("create-exit");
                    result = new { trees = compilation.SyntaxTrees.Select(t => t.GetText().ToString()).ToArray(), diagnostics = diagnostics(compilation.GetDiagnostics()) };
                }
                catch(Exception exception)
                {
                    failure = new { type = exception.GetType().FullName, exception.Message, phase = trace.Last() };
                }

                adversaries.Add(new { mode, arm = eager ? "eager" : "lazy", trace, enumeration, result, failure });
            }
        }

        output["adversaries"] = adversaries;

        var variants = new List<object>();
        var constant = "#if SELECTED\npublic class C { public int Read() => 1; }\n#else\npublic class C { public Missing Read() => 1; }\n#endif";
        foreach(var name in new[] { "base", "symbols", "path", "encoding", "checksum", "language", "documentation", "kind", "malformed" })
        {
            var options = new CSharpParseOptions(name == "language" ? LanguageVersion.CSharp6 : LanguageVersion.Default,
                name == "documentation" ? DocumentationMode.Diagnose : DocumentationMode.Parse,
                name == "kind" ? SourceCodeKind.Script : SourceCodeKind.Regular,
                name == "symbols" ? ["SELECTED"] : []);
            var tree = CSharpSyntaxTree.ParseText(SourceText.From(name == "malformed" ? "class {" : constant,
                name == "encoding" ? Encoding.UTF8 : null, name == "checksum" ? SourceHashAlgorithm.Sha256 : SourceHashAlgorithm.Sha1),
                options, name == "path" ? "changed.cs" : "");
            var compilation = CSharpCompilation.Create("KeyControl", [tree], [core], compilationOptions);
            variants.Add(new
            {
                name,
                snapshot = snapshot(tree),
                diagnostics = diagnostics(tree.GetDiagnostics()),
                compilationDiagnostics = diagnostics(compilation.GetDiagnostics())
            });
        }

        output["keyVariants"] = variants;
        var runtimeTree = CSharpSyntaxTree.ParseText("public class Counter { static int count; public static int Next() => ++count; }");
        var runtimeRows = new List<object>();
        for(var i = 0; i < 2; i++)
        {
            var compilation = CSharpCompilation.Create("Fresh" + i, [runtimeTree], [core], compilationOptions);
            using var image = new MemoryStream();
            var emitted = compilation.Emit(image);
            if(!emitted.Success)
            {
                throw new InvalidOperationException(json(diagnostics(emitted.Diagnostics)));
            }

            var assembly = Assembly.Load(image.ToArray());
            var method = assembly.GetType("Counter")!.GetMethod("Next")!;
            runtimeRows.Add(new
            {
                assembly = assembly.FullName,
                first = method.Invoke(null, null),
                second = method.Invoke(null, null),
                sameTree = ReferenceEquals(compilation.SyntaxTrees.Single(), runtimeTree)
            });
        }

        output["freshRuntime"] = runtimeRows;
        output["keySnapshots"] = root.GetProperty("keys").EnumerateObject().Where(k =>
            root.GetProperty("keyHosts").GetProperty(k.Name).EnumerateArray().Any(h => h.GetString()!.Contains("Version=" + version + ",")))
            .Select(k =>
            {
                var tree = parse(k.Value);
                var before = json(snapshot(tree));
                var first = CSharpCompilation.Create("OwnerA", [tree], [core], compilationOptions);
                var second = CSharpCompilation.Create("OwnerB", [tree], [core], compilationOptions);
                _ = tree.WithChangedText(SourceText.From("class Different {}"));
                return new
                {
                    key = k.Name,
                    snapshot = snapshot(tree),
                    shared = ReferenceEquals(first.SyntaxTrees.Single(), second.SyntaxTrees.Single()),
                    unchanged = before == json(snapshot(tree))
                };
            }).ToArray();
        File.WriteAllText(args[1], JsonSerializer.Serialize(output, new JsonSerializerOptions { WriteIndented = true }));
    }
}