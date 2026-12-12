using System.Collections.Immutable;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

var scratch = Path.GetFullPath(args[0]);
Directory.CreateDirectory(scratch);
var core = MetadataReference.CreateFromFile(typeof(object).Assembly.Location);
var sources = new[]
{
    "[assembly:System.Reflection.AssemblyVersion(\"1.0.0.0\")] public class Value { public static int Number => 1; }",
    "[assembly:System.Reflection.AssemblyVersion(\"2.0.0.0\")] public class Value { public static string Number => \"two\"; }",
};
var emitted = new List<object>();
var paths = new List<string>();
for(var i = 0; i < sources.Length; i++)
{
    var path = Path.Combine(scratch, "v" + (i + 1), "Identity.dll");
    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
    var compilation = CSharpCompilation.Create("Identity", [CSharpSyntaxTree.ParseText(sources[i])], [core],
        new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
    var result = compilation.Emit(path);
    if(!result.Success)
    {
        throw new InvalidOperationException(string.Join("\n", result.Diagnostics));
    }

    paths.Add(path);
    emitted.Add(new { source = sources[i], path, sha256 = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path))), assembly = AssemblyName.GetAssemblyName(path).FullName });
}

var first = MetadataReference.CreateFromFile(paths[0]);
var second = MetadataReference.CreateFromFile(paths[0]);
var aliased = MetadataReference.CreateFromFile(paths[0], MetadataReferenceProperties.Assembly.WithAliases(["chosen"]));
var embedded = MetadataReference.CreateFromFile(paths[0], MetadataReferenceProperties.Assembly.WithEmbedInteropTypes(true));
var differentVersion = MetadataReference.CreateFromFile(paths[1]);
object Inspect(MetadataReference reference, string source)
{
    var compilation = CSharpCompilation.Create("Consumer", [CSharpSyntaxTree.ParseText(source)], [core, reference],
        new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
    return new { source, file = (reference as PortableExecutableReference)?.FilePath,
        aliases = reference.Properties.Aliases.ToArray(), reference.Properties.EmbedInteropTypes,
        diagnostics = compilation.GetDiagnostics().Select(d => new { d.Id, severity = d.Severity.ToString(), message = d.GetMessage() }).ToArray() };
}

using var owner = AssemblyMetadata.CreateFromImage(File.ReadAllBytes(paths[0]));
var ownedReference = owner.GetReference();
var beforeDispose = Inspect(ownedReference, "public class C { public int Read() => Value.Number; }");
owner.Dispose();
object afterDispose;
try
{
    afterDispose = Inspect(ownedReference, "public class C { public int Read() => Value.Number; }");
}
catch(Exception error)
{
    afterDispose = new { exception = error.GetType().FullName, error.Message };
}

var plain = "public class C { public int Read() => Value.Number; }";
var aliasSource = "extern alias chosen; public class C { public int Read() => chosen::Value.Number; }";
var sharedPath = Path.Combine(scratch, "replaceable.dll");
File.Copy(paths[0], sharedPath, true);
var oldSnapshot = MetadataReference.CreateFromFile(sharedPath);
_ = Inspect(oldSnapshot, plain);
File.Copy(paths[1], sharedPath, true);
var newSnapshot = MetadataReference.CreateFromFile(sharedPath);
var parseInputs = Enumerable.Range(0, 5).Select(i => "public class Item" + i + " { }").ToArray();
var lazyCalls = new List<SyntaxTree>();
IEnumerable<SyntaxTree> Trees()
{
    foreach(var input in parseInputs)
    {
        var tree = CSharpSyntaxTree.ParseText(input);
        lazyCalls.Add(tree);
        yield return tree;
    }
}

var lazyCompilation = CSharpCompilation.Create("Lazy", Trees(), [core], new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
var eagerCalls = parseInputs.Select(input => CSharpSyntaxTree.ParseText(input)).ToArray();
var eagerCompilation = CSharpCompilation.Create("Eager", eagerCalls, [core], new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
Console.WriteLine(JsonSerializer.Serialize(new
{
    enumeration = new
    {
        inputs = parseInputs,
        lazy = lazyCalls.Select((tree, index) => new { index, source = tree.GetText().ToString(), retained = lazyCompilation.SyntaxTrees.Contains(tree) }).ToArray(),
        eager = eagerCalls.Select((tree, index) => new { index, source = tree.GetText().ToString(), retained = eagerCompilation.SyntaxTrees.Contains(tree) }).ToArray(),
        lazyDiagnostics = lazyCompilation.GetDiagnostics().Select(d => d.ToString()).ToArray(),
        eagerDiagnostics = eagerCompilation.GetDiagnostics().Select(d => d.ToString()).ToArray(),
    },
    schema = 1, roslyn = typeof(CSharpCompilation).Assembly.FullName, emitted,
    samePathSamePropertiesSameObject = ReferenceEquals(first, second),
    plain = Inspect(first, plain), aliasAsPlain = Inspect(aliased, plain),
    aliasQualified = Inspect(aliased, aliasSource), plainAsQualified = Inspect(first, aliasSource),
    embedded = Inspect(embedded, plain), differentVersion = Inspect(differentVersion, plain),
    disposal = new { beforeDispose, afterDispose },
    replacedPath = new { path = sharedPath, oldSnapshot = Inspect(oldSnapshot, plain), newSnapshot = Inspect(newSnapshot, plain) },
}, new JsonSerializerOptions { WriteIndented = true }));
