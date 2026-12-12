using System.Collections.Immutable;
using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Mist.Backends.CSharpTranspiler;
using Mist.Common.Diagnostics;
using Mist.Driver.Contracts;
using Mist.Backends.Contracts;

var root = Path.GetFullPath(args[0]);
Directory.CreateDirectory(root);
var rows = new List<object>();
var marks = new List<string>();
var log = Path.Combine(root, "controls.json");
void Check(bool condition, string detail)
{
    if(!condition) { throw new InvalidOperationException(detail); }
    marks.Add(detail);
}
void Mark(string name)
{
    var observer = typeof(CSharpCompilationDriver).Assembly.GetType("Mist.Backends.CSharpTranspiler.MistBranchProbe");
    observer?.GetMethod("Record", BindingFlags.Public | BindingFlags.Static)!.Invoke(null, [-2, "control-case", new { name }]);
}
(string Project, string Bin) Input(string name, string? source)
{
    var project = Path.Combine(root, name, "source");
    var bin = Path.Combine(root, name, "bin");
    Directory.CreateDirectory(project);
    if(source is not null) { File.WriteAllText(Path.Combine(project, "Program.cs"), source); }
    return (project, bin);
}
BackendResult Compile(string name, (string Project, string Bin) input, ProjectOutputType kind = ProjectOutputType.Library,
    ImmutableArray<string> references = default, ImmutableArray<RuntimeAsset> assets = default,
    ImmutableArray<ExternalAssembly> external = default)
{
    Mark(name);
    var diagnostics = new DiagnosticBag(PipelineStage.Backend);
    var result = CSharpCompilationDriver.Compile(input.Project, input.Bin, "OwnerControl", diagnostics,
        emittedFileCount: 13, additionalReferencePaths: references, outputType: kind, externalAssemblies: external,
        runtimeIdentifiers: ["osx-arm64"], runtimeAssets: assets);
    rows.Add(new { name, result.Succeeded, result.EmittedFileCount, result.RuntimeAssetsDeployed,
        native = result.Native.IsDefault ? [] : result.Native.Select(d => new { d.Code, d.Severity, d.Message }).ToArray(),
        diagnostics = result.Diagnostics.Select(d => new { code = d.Number.Value, d.Message }).ToArray(),
        files = Directory.GetFiles(input.Bin).Select(Path.GetFileName).ToArray() });
    return result;
}
void Run(BackendResult result, string expected)
{
    var start = new ProcessStartInfo("/Users/lynxstar/.dotnet/dotnet") {
        RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
    start.ArgumentList.Add(result.PrimaryArtifactPath!);
    using var process = Process.Start(start);
    if(process is null) { throw new InvalidOperationException("runtime process absent"); }
    var stdout = process.StandardOutput.ReadToEnd();
    var stderr = process.StandardError.ReadToEnd();
    process.WaitForExit();
    rows.Add(new { runtime = result.PrimaryArtifactPath, exit = process.ExitCode, stdout, stderr });
    Check(process.ExitCode == 0 && stdout.Trim() == expected && stderr.Length == 0, "runtime stdout " + expected);
}
void Library(string path, string text)
{
    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
    var compilation = CSharpCompilation.Create("Support", [CSharpSyntaxTree.ParseText(text)], CSharpCompilationDriver.CoreReferences,
        new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
    var emitted = compilation.Emit(path);
    Check(emitted.Success, "direct C# fixture " + path);
}
try
{
    var empty = Input("empty", null);
    var result = Compile("no-csharp", empty);
    Check(!result.Succeeded && Directory.GetFiles(empty.Bin).Length == 0, "no source refuses before parse/create/emit");
    var bad = Input("invalid", "public class Bad { public void Run() { Missing(); } }");
    result = Compile("invalid", bad);
    Check(!result.Succeeded && !File.Exists(Path.Combine(bad.Bin, "OwnerControl.dll")), "Emit failure deletes partial dll");
    var lib = Input("library", "public class Widget { }");
    result = Compile("library", lib);
    Check(result.Succeeded && File.Exists(Path.Combine(lib.Bin, "OwnerControl.runtimeconfig.json")), "library writes runtimeconfig");
    var exe = Input("exe", "public class Program { public static void Main() { System.Console.WriteLine(\"owner-control\"); } }");
    result = Compile("executable", exe, ProjectOutputType.Executable);
    Check(result.Succeeded, "executable succeeds"); Run(result, "owner-control");
    var consumer = Path.Combine(root, "Consumer.dll");
    File.WriteAllBytes(consumer, FacadeEmitter.Emit("Consumer", "OwnerControl", new Version(0,0,0,0), []).AsSpan());
    var cycle = Input("cycle", "public class Widget { }");
    result = Compile("cycle", cycle, external: [new ExternalAssembly("Consumer", consumer, [], null, ReferenceKind.Assembly)]);
    Check(!result.Succeeded && Directory.GetFiles(cycle.Bin).Length == 0, "root cycle refuses before source acquisition");
    var support = Path.Combine(root, "ref", "Support.dll");
    var runtime = Path.Combine(root, "rid", "Support.dll");
    Library(support, "public class Helper { public static string Answer() => \"reference\"; }");
    Library(runtime, "public class Helper { public static string Answer() => \"runtime\"; }");
    var dependent = Input("dependent", "public class Program { public static void Main() { System.Console.WriteLine(Helper.Answer()); } }");
    var missing = Path.Combine(root, "missing.dll");
    result = Compile("reference-with-missing", dependent, ProjectOutputType.Executable, [support, missing]);
    Check(result.Succeeded, "missing additional reference filtered without changing present reference order"); Run(result,"reference");
    result = Compile("warm-reference", dependent, ProjectOutputType.Executable, [support, missing]);
    Check(result.Succeeded, "warm output succeeds"); Run(result,"reference");
    result = Compile("managed-runtime-override", dependent, ProjectOutputType.Executable, [support],
        [new RuntimeAsset(runtime,"osx-arm64",RuntimeAssetKind.Managed), new RuntimeAsset(missing,"osx-arm64",RuntimeAssetKind.Native)]);
    Check(result.Succeeded && result.RuntimeAssetsDeployed == 1,"managed runtime claim overrides reference and missing asset ignored"); Run(result,"runtime");
    var blocked = Input("blocked-copy", "public class Widget { }");
    Directory.CreateDirectory(Path.Combine(blocked.Bin,"Support.dll"));
    result = Compile("copy-refusal", blocked, references:[support]);
    Check(result.Succeeded,"copy IOException is swallowed by current contract");
    File.WriteAllText(Path.Combine(lib.Project,"Program.cs"),"public class Bad { public void Run() { Missing(); } }");
    result = Compile("warm-emit-failure", lib);
    Check(!result.Succeeded && !File.Exists(Path.Combine(lib.Bin,"OwnerControl.dll")) && File.Exists(Path.Combine(lib.Bin,"OwnerControl.runtimeconfig.json")),"Emit failure deletes dll but keeps prior runtimeconfig");
    result = Compile("warm-plan-failure", exe, ProjectOutputType.Executable,
        external:[new ExternalAssembly("Consumer",consumer,[],null,ReferenceKind.Assembly)]);
    Check(!result.Succeeded && File.Exists(Path.Combine(exe.Bin,"OwnerControl.dll")),"early plan refusal leaves prior output untouched");
    var asp = Path.Combine(root, "Microsoft.AspNetCore.App", "absent.dll");
    var aspInput = Input("asp-marker", "public class Widget { }");
    result = Compile("asp-runtimeconfig-marker", aspInput, references:[asp]);
    Check(result.Succeeded && File.ReadAllText(Path.Combine(aspInput.Bin,"OwnerControl.runtimeconfig.json")).Contains("frameworks"),"runtimeconfig uses planned path marker even when absent");
}
finally
{
    File.WriteAllText(log, JsonSerializer.Serialize(new { schema=1, rows, checks=marks }, new JsonSerializerOptions { WriteIndented=true }));
    Console.WriteLine(log);
}
