// Tier 3 (Component): what `new(...)` binds to, asserted on the model for the reason ProgramModelProbe
// gives. C# has target-typed new of its own, so emitting the resolved type is the only thing that
// distinguishes Mist's answer from Roslyn's.

using System.Collections.Immutable;
using Mist.Backends.Contracts;
using Mist.Backends.CSharpTranspiler.AmbientProvider.Conversions;
using Mist.Common.Diagnostics;
using Mist.Common.Source;
using Mist.Driver.Contracts;
using Mist.Lexing;
using Mist.Parsing;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Backend;
using CompilationUnit = Mist.Driver.Contracts.CompilationUnit;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Tests.Semantics;

[Trait("Tier", "3")]
public sealed class TargetTypedNewTests : IDisposable
{
    private const string NoTargetId = "MIST0378";
    private const string NotConstructibleId = "MIST0380";

    private const string Fixtures = """
        public class Point
        {
            public int X;

            public Point(int x) { X = x; }
        }

        public class Tag
        {
            public Tag(int number) { }

            public Tag(string label) { }

            public Tag(int first, int second) { }
        }

        public class Holder
        {
            public Tag Inner;

            public Holder(Tag inner) { Inner = inner; }
        }

        public class Sink
        {
            public static int Take(Point p) { return 1; }

            public static int Wide(Point p) { return 1; }

            public static int Wide(Tag t) { return 2; }
        }
        """;

    private readonly string outputDir;

    public TargetTypedNewTests()
    {
        outputDir = Path.Combine(Path.GetTempPath(), "MistTargetNew_" + Guid.NewGuid().ToString("N"));
        _ = Directory.CreateDirectory(outputDir);
    }

    public void Dispose()
    {
        if(Directory.Exists(outputDir))
        {
            try { Directory.Delete(outputDir, recursive: true); } catch { /* a leaked temp dir is not worth failing a test over */ }
        }

        GC.SuppressFinalize(this);
    }

    [Fact]
    public void AnExplicitlyTypedLocal_SuppliesTheTarget()
    {
        var creation = SingleNew("Point made = new(1);");

        Assert.Equal("Probe.Point", creation.Type.FullyQualifiedName);
    }

    [Fact]
    public void AnAssignmentToAnExistingLocal_SuppliesTheTarget()
    {
        var model = BuildModel("Point first = new(1); first = new(2);", "", out _);
        var assignment = Assert.IsType<AssignmentExpression>(LastExpressionStatement(model).Expression);
        var creation = Assert.IsType<NewExpression>(assignment.Value);

        Assert.Equal("Probe.Point", creation.Type.FullyQualifiedName);
    }

    [Fact]
    public void AReturnStatement_SuppliesTheTarget()
    {
        var model = BuildModel(
            "var unused = 0;",
            extraTypes: """
                public class Maker
                {
                    public static Point Make() { return new(3); }
                }
                """,
            out _);

        var make = Assert.IsType<ClassType>(model.TypesByFQN["Probe.Maker"]).MethodsList.Single(m => m.Name == "Make");
        var returned = make.Body!.Statements.OfType<ReturnStatement>().Single();
        var creation = Assert.IsType<NewExpression>(returned.Value);

        Assert.Equal("Probe.Point", creation.Type.FullyQualifiedName);
    }

    [Fact]
    public void AFieldInitializer_SuppliesTheTarget()
    {
        var model = BuildModel(
            "var unused = 0;",
            extraTypes: "public class Box { public Point Origin = new(4); }",
            out _);

        var field = Assert.IsType<ClassType>(model.TypesByFQN["Probe.Box"]).FieldsList.Single(f => f.Name == "Origin");
        var creation = Assert.IsType<NewExpression>(field.Initializer);

        Assert.Equal("Probe.Point", creation.Type.FullyQualifiedName);
    }

    [Fact]
    public void AParameterAtAnArgumentPosition_SuppliesTheTarget()
    {
        var invocation = SingleInvocation("var taken = Sink.Take(new(5));");
        var creation = Assert.IsType<NewExpression>(Assert.Single(invocation.Arguments));

        Assert.Equal("Probe.Point", creation.Type.FullyQualifiedName);
    }

    [Fact]
    public void AConstructedGeneric_SuppliesTheTarget()
    {
        var creation = SingleNew(
            "Pair<int> paired = new(1, 2);",
            extraTypes: """
                public class Pair<T>
                {
                    public Pair(T first, T second) { }
                }
                """);

        Assert.Equal("Probe.Pair<Int32>", creation.Type.FullyQualifiedName);
    }

    [Fact]
    public void ANestedTargetTypedNew_TakesTheParameterTypeNotTheOuterTarget()
    {
        var outer = SingleNew("Holder held = new(new(6));");
        var inner = Assert.IsType<NewExpression>(Assert.Single(outer.Arguments));

        Assert.Equal("Probe.Holder", outer.Type.FullyQualifiedName);
        Assert.Equal("Probe.Tag", inner.Type.FullyQualifiedName);
    }

    [Theory]
    [InlineData("Tag t = new(7);", "Standard.Int32")]
    [InlineData("Tag t = new(\"seven\");", "Standard.String")]
    public void TheConstructorIsSelectedByArgumentType(string statement, string expectedParameterType)
    {
        var creation = SingleNew(statement);

        Assert.NotNull(creation.Constructor);
        var parameter = Assert.Single(creation.Constructor.ParametersList);
        Assert.Equal(expectedParameterType, parameter.Type.FullyQualifiedName);
    }

    [Fact]
    public void TheConstructorIsSelectedByArity()
    {
        var creation = SingleNew("Tag t = new(1, 2);");

        Assert.NotNull(creation.Constructor);
        Assert.Equal(2, creation.Constructor.ParametersList.Count);
    }

    [Theory]
    [InlineData("var loose = new(1);", NoTargetId)]
    [InlineData("var wide = Sink.Wide(new(1));", "MIST0386")]
    public void AnUnsettledConstruction_ReportsTheOwningFailure(string statement, string diagnosticId)
    {
        var diagnostics = BuildRun(statement);

        _ = Assert.Single(Errors(diagnostics, diagnosticId));
        _ = Assert.Single(diagnostics.Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));
    }

    /// <summary>
    /// A type parameter reaches the target position without being a class or a struct, which is the
    /// case C# also refuses absent a <c>new()</c> constraint.
    /// </summary>
    [Fact]
    public void ATargetNothingCanConstruct_IsRefused()
    {
        var diagnostics = BuildRun(
            "var unused = 0;",
            extraTypes: """
                public class Forge
                {
                    public static void Make<T>() { T made = new(); }
                }
                """);

        var reported = Assert.Single(Errors(diagnostics, NotConstructibleId));
        Assert.Contains("T", reported.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("type Either = int | string;", "new Either(5)", "int | string")]
    [InlineData("type Pair = (int, string);", "new Pair(1, \"a\")", "(int, string)")]
    [InlineData("type Either<T> = T | string;", "new Either<int>(5)", "int | string")]
    [InlineData("type Small = byte?;", "new Small(200 + 100)", "byte | void")]
    public void ANamedCreationOfAnAliasOfAShape_IsRefused(string alias, string creation, string shown)
    {
        var diagnostics = BuildRun($"var made = {creation};", extraTypes: alias);

        var reported = Assert.Single(diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        Assert.Equal(NotConstructibleId, reported.Number.Value);
        Assert.Contains($"'{shown}'", reported.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Point made = new(1);")]
    [InlineData("Tag t = new(1, 2);")]
    [InlineData("Holder held = new(new(6));")]
    [InlineData("var taken = Sink.Take(new(5));")]
    [InlineData("var made = new Spot(1);")]
    [InlineData("var made = new Maybe(1);")]
    [InlineData("var made = new Small(2 + 3);")]
    [InlineData("var made = new Small(new Point(1).X switch { 1 => 5, _ => 2 + 3 });")]
    [InlineData("var made = new Pair((2 + 3, 1));")]
    public void AWellFormedTargetTypedNew_IsNotRefused(string statement)
    {
        var diagnostics = BuildRun(statement, extraTypes: "type Spot = Point; type Maybe = int?; type Small = byte?; type Pair = (byte, int) | void;");

        Assert.Empty(Errors(diagnostics, NoTargetId));
        Assert.Empty(Errors(diagnostics, NotConstructibleId));
    }

    private static IEnumerable<Diagnostic> Errors(ImmutableArray<Diagnostic> diagnostics, string id)
    {
        return diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error && d.Number.Value == id);
    }

    private NewExpression SingleNew(string statement, string extraTypes = "")
    {
        return Assert.IsType<NewExpression>(InitializerOf(statement, extraTypes));
    }

    private InvocationExpression SingleInvocation(string statement, string extraTypes = "")
    {
        return Assert.IsType<InvocationExpression>(InitializerOf(statement, extraTypes));
    }

    private Expression InitializerOf(string statement, string extraTypes)
    {
        var model = BuildModel(statement, extraTypes, out _);
        var declaration = Run(model).Body!.Statements.OfType<LocalDeclarationStatement>().Last();

        Assert.NotNull(declaration.Initializer);
        return declaration.Initializer;
    }

    private static ExpressionStatement LastExpressionStatement(ProgramModelClass model)
    {
        return Run(model).Body!.Statements.OfType<ExpressionStatement>().Last();
    }

    private static Method Run(ProgramModelClass model)
    {
        return Assert.IsType<ClassType>(model.TypesByFQN["Probe.Probe"]).MethodsList.Single(m => m.Name == "Run");
    }

    private ImmutableArray<Diagnostic> BuildRun(string statement, string extraTypes = "")
    {
        _ = BuildModel(statement, extraTypes, out var diagnostics);
        return diagnostics;
    }

    private ProgramModelClass BuildModel(string statement, string extraTypes, out ImmutableArray<Diagnostic> diagnostics)
    {
        var source = $$"""
            namespace Probe;

            {{Fixtures}}

            {{extraTypes}}

            public class Probe
            {
                public static void Run()
                {
                    {{statement}}
                }
            }
            """;

        return Build(source, out diagnostics);
    }

    private ProgramModelClass Build(string source, out ImmutableArray<Diagnostic> diagnostics)
    {
        var fileName = Path.Combine(outputDir, "Program.mist");
        var parseDiagnostics = new DiagnosticBag();

        var sourceText = new SourceText(fileName, source);
        var tokens = new MistLexer().Lex(sourceText, parseDiagnostics);
        var parseResult = new MistParser().Parse(tokens, parseDiagnostics);

        Assert.NotNull(parseResult.Root);
        Assert.Empty(parseDiagnostics.ToImmutableArray().Where(d => d.Severity == DiagnosticSeverity.Error));

        var options = new CompilerOptions(
            ProjectFolder: outputDir,
            SourcePaths: ImmutableArray.Create(fileName),
            Backend: new BackendId("csharp"),
            OutputDirectory: outputDir,
            BinDirectory: Path.Combine(outputDir, "bin"),
            ProjectName: "Probe",
            NamespaceRoot: "Probe",
            OutputType: ProjectOutputType.Library);

        var buildDiagnostics = new DiagnosticBag();
        var programModel = ProgramModelBuilder.Build(
            new MistCompilation(ImmutableArray.Create(new CompilationUnit(sourceText, "Probe", outputDir) { Ast = parseResult.Root }), OutputType: ProjectOutputType.Library),
            options,
            buildDiagnostics,
            new StandardTypesAmbientProvider());

        diagnostics = buildDiagnostics.ToImmutableArray();
        return Assert.IsType<ProgramModelClass>(programModel);
    }

    private sealed class StandardTypesAmbientProvider : IAmbientTypeProvider
    {
        public void BuildAndRegister(ProgramModelClass programModel)
        {
            programModel.TypeInterner.RegisterConversions(new CSharpConversions());
            AmbientProviderTestHelper.RegisterStandardTypes(programModel);

            foreach(var type in programModel.TypesByFQN.Values)
            {
                if(type is DeclaredType { NamespaceName: "Standard" } standardType)
                {
                    standardType.Assembly = MistAssembly.Ambient;
                }
            }
        }
    }
}