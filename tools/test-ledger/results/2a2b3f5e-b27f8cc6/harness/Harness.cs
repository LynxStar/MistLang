// MIST-3044 fixed-input harness: builds each owned input <warmups> + <repeats> times on the main thread.
// The temporary probe in ProgramModelBuilder.Build writes one record per build to MIST3044_DIR; the
// record's project name is the input name, and its sequence number orders the iterations.
// usage: Mist.Tests <warmups> <repeats>
using System.Collections.Immutable;
using System.Globalization;
using Mist.Backends.Contracts;
using Mist.Backends.CSharpTranspiler.AmbientProvider;
using Mist.Common.Diagnostics;
using Mist.Common.Source;
using Mist.Driver.Contracts;
using Mist.Lexing;
using Mist.Parsing;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Backend;
using Mist.Tests.Helpers;
using CompilationUnit = Mist.Driver.Contracts.CompilationUnit;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

var warmups = int.Parse(args[0], CultureInfo.InvariantCulture);
var repeats = int.Parse(args[1], CultureInfo.InvariantCulture);
var folder = Path.Combine(Path.GetTempPath(), "mist3044-harness");
var stdlib = StdlibTestHelper.LoadStdlib();

const string Small = """
    namespace Probe;

    public class Counter
    {
        public Counter(int start) { }

        public int Next(int step) { return step + 1; }
    }

    public class Probe
    {
        public static void Run()
        {
            var counter = new Counter(1);
            var next = counter.Next(2);
        }
    }
    """;

const string Median = """
    namespace Probe;

    public class Fahrenheit
    {
        public Fahrenheit(double degrees) { }
    }

    public class Kelvin
    {
        public Kelvin(double degrees) { }
    }

    public class Celsius
    {
        public Celsius(double degrees) { }

        public static implicit operator Fahrenheit(Celsius c) { return new Fahrenheit(1.0); }

        public static explicit operator Kelvin(Celsius c) { return new Kelvin(1.0); }
    }

    public class Measurement
    {
        public Measurement() { }
    }

    public class Weight : Measurement
    {
        public Weight() { }

        public static explicit operator Kelvin(Weight w) { return new Kelvin(2.0); }
    }

    public class Probe
    {
        public static void Run()
        {
            var celsius = new Celsius(1.0);
            var weight = new Weight();
            var kelvin = (Kelvin)celsius;
        }
    }
    """;

const string Large = """
    namespace Probe;

    public class Fahrenheit
    {
        public Fahrenheit(double degrees) { }
    }

    public class Kelvin
    {
        public Kelvin(double degrees) { }
    }

    public class Celsius
    {
        public Celsius(double degrees) { }

        public static implicit operator Fahrenheit(Celsius c) { return new Fahrenheit(1.0); }

        public static explicit operator Kelvin(Celsius c) { return new Kelvin(1.0); }
    }

    public class Measurement
    {
        public Measurement() { }
    }

    public class Weight : Measurement
    {
        public Weight() { }

        public static explicit operator Kelvin(Weight w) { return new Kelvin(2.0); }
    }

    public class Meters
    {
        public Meters(double v) { }
    }

    public class Feet
    {
        public Feet(double v) { }

        public static implicit operator Feet(Meters m) { return new Feet(3.0); }
    }

    public enum Rank : int
    {
        Low = 1,
        High = 2
    }

    public class Ledger
    {
        public Ledger() { }

        public int Total(int a, int b) { return a + b; }

        public int Total(int a, int b, int c) { return a + b + c; }

        public double Total(double a, double b) { return a + b; }

        public bool Above(int limit)
        {
            var sum = Total(1, 2);
            if(sum > limit)
            {
                return true;
            }

            return false;
        }

        public int Count(int upTo)
        {
            var seen = 0;
            for(var i = 0; i < upTo; i++)
            {
                seen = seen + i;
            }

            return seen;
        }
    }

    public class Probe
    {
        public static void Run()
        {
            var celsius = new Celsius(1.0);
            var weight = new Weight();
            var meters = new Meters(2.0);
            var ledger = new Ledger();
            var kelvin = (Kelvin)celsius;
            var other = (Kelvin)weight;
            var total = ledger.Total(1, 2, 3);
            var wide = ledger.Total(1.0, 2.0);
            var above = ledger.Above(total);
            var rank = Rank.High;
        }
    }
    """;

const string Library = """
    namespace Library;

    public class Shared
    {
        public Shared() { }

        public int Twice(int value) { return value + value; }
    }
    """;

const string UsesLibrary = """
    using Library;

    namespace Probe;

    public class Probe
    {
        public static void Run()
        {
            var shared = new Shared();
            var twice = shared.Twice(2);
        }
    }
    """;

const string Standard = """
    using Standard;

    namespace Probe;

    public class Probe
    {
        public static void Run()
        {
            var numbers = new List<int>();
            numbers.Add(1);
            var first = numbers[0];
            var text = "a" + "b";
        }
    }
    """;

Run("zero-unit", () => (new MistCompilation([], OutputType: ProjectOutputType.Library), new NoAmbient()));
Run("shell-small", () => (Single(Small), new Shells()));
Run("shell-median", () => (Single(Median), new Shells()));
Run("shell-large", () => (Single(Large), new Shells()));
Run("shell-referenced", () =>
{
    var library = new MistProject("Library", Path.Combine(folder, "Library"), Path.Combine(folder, "Library", "mist.toml"));
    var unit = new CompilationUnit(Parse(Path.Combine(folder, "Library", "Library.mist"), Library, out var root), "Probe", Path.Combine(folder, "Library"))
    {
        OriginProjectPath = library.CanonicalTomlPath,
        Ast = root,
    };
    var compilation = Single(UsesLibrary);
    return (compilation with { Units = compilation.Units.Add(unit), Projects = [library] }, new Shells());
});
Run("standard-stub", () => (WithStandard(), new StubAmbientTypeSource()));
Run("standard-clr", () => (WithStandard(), AmbientTypeProviderV2Factory.Create("net10.0", [], new DiagnosticBag())));
Console.WriteLine("harness complete");

void Run(string name, Func<(MistCompilation Compilation, IAmbientTypeProvider Ambient)> input)
{
    var options = new CompilerOptions(
        ProjectFolder: folder,
        SourcePaths: [Path.Combine(folder, "Program.mist")],
        Backend: new BackendId("csharp"),
        OutputDirectory: folder,
        BinDirectory: Path.Combine(folder, "bin"),
        ProjectName: name,
        NamespaceRoot: "Probe",
        OutputType: ProjectOutputType.Library);
    var errors = 0;
    for(var i = 0; i < warmups + repeats; i++)
    {
        var (compilation, ambient) = input();
        var diagnostics = new DiagnosticBag();
        var model = ProgramModelBuilder.Build(compilation, options, diagnostics, ambient);
        errors += diagnostics.ToImmutableArray().Count(d => d.Severity == DiagnosticSeverity.Error);
        GC.KeepAlive(model);
        (ambient as IDisposable)?.Dispose();
    }

    Console.WriteLine(name + "\tbuilds=" + (warmups + repeats).ToString(CultureInfo.InvariantCulture) + "\terrors=" + errors.ToString(CultureInfo.InvariantCulture));
}

MistCompilation Single(string source)
{
    var text = Parse(Path.Combine(folder, "Program.mist"), source, out var root);
    return new MistCompilation([new CompilationUnit(text, "Probe", folder) { Ast = root }], OutputType: ProjectOutputType.Library);
}

MistCompilation WithStandard()
{
    var text = Parse("Probe.mist", Standard, out var root);
    return new MistCompilation(stdlib.Add(new CompilationUnit(text, "Probe", folder) { Ast = root }), OutputType: ProjectOutputType.Library)
    {
        HasStandardLibrary = true,
    };
}

static SourceText Parse(string path, string source, out Storm.Runtime.SyntaxNode root)
{
    var diagnostics = new DiagnosticBag();
    var text = new SourceText(path, source);
    var parsed = new MistParser().Parse(new MistLexer().Lex(text, diagnostics), diagnostics);
    if(parsed.Root is null || diagnostics.HasErrors)
    {
        throw new InvalidOperationException(path + " did not parse: " + string.Join("; ", diagnostics.ToImmutableArray().Select(d => d.Message)));
    }

    root = parsed.Root;
    return text;
}

internal sealed class NoAmbient : IAmbientTypeProvider
{
    public void BuildAndRegister(ProgramModelClass programModel)
    {
    }
}

// The same registration ProgramModelProbe's private provider performs.
internal sealed class Shells : IAmbientTypeProvider
{
    public void BuildAndRegister(ProgramModelClass programModel)
    {
        AmbientProviderTestHelper.RegisterStandardTypes(programModel);

        foreach(var type in programModel.TypesByFQN.Values)
        {
            if(type is DeclaredType { NamespaceName: "Standard" } standardType)
            {
                standardType.Assembly = MistAssembly.Ambient;
            }
        }

        if(programModel.TypesByFQN[WellKnownTypes.String.FullyQualifiedName] is ClassType stringType)
        {
            stringType.PropertiesList.Add(new Property(
                "Length",
                programModel.TypesByFQN[WellKnownTypes.Int32.FullyQualifiedName],
                new MemberModifiers { Accessibility = Accessibility.Public, IsIntrinsic = true })
            {
                Getter = new PropertyAccessor(),
            });
        }
    }
}
