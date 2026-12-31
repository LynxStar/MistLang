using Mist.Common.Diagnostics;
using Mist.Common.Source;
using Mist.Generated;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Scaffolding;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using DriverUnit = Mist.Driver.Contracts.CompilationUnit;
using Model = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Tests.Construction;

[Trait("Tier", "2")]
public sealed class CompilationUnitConstructionTests
{
    private static readonly string Root = OperatingSystem.IsWindows() ? @"C:\work" : "/work";

    [Fact]
    public void EachUnitsTreeAndMetadataDetermineItsSourceNamespaceAndAssembly()
    {
        var model = new Model();
        var self = model.AddSelfAssembly("Application");
        var standard = model.AddStandardAssembly();
        var referencePath = Path.Combine(Root, "Reference", "mist.toml");
        var reference = model.AddReferenceAssembly("Dependency", referencePath);
        var diagnostics = new DiagnosticBag();
        var builder = new CompilationUnitBuilder(new BuilderContext(model, diagnostics, NullAmbientTypeProvider.Instance));
        var inputs = new[]
        {
            (Unit("Reference", "Domain", "ReferencedRoot", "ReferencedType") with { OriginProjectPath = referencePath }, reference),
            (Unit("User", "Services", "UserRoot", "UserType"), self),
            (Unit("Standard", "Bootstrap", "Standard", "StandardType") with { IsStdlib = true }, standard),
        };

        foreach(var (input, assembly) in inputs)
        {
            Assert.NotNull(builder.Build(input));
            var unit = Assert.Single(assembly.CompilationUnits);
            var type = Assert.IsType<ClassType>(Assert.Single(unit.Types));
            var ast = Assert.IsType<CompilationUnitNode>(input.Ast);
            var declaration = Assert.IsType<BodyTypeTypeDeclarationNode>(Assert.Single(ast.GetTypes()));
            var directory = Path.GetFileName(Path.GetDirectoryName(input.Source.Path));

            Assert.Equal(input.Source.Path, unit.SourcePath);
            Assert.Equal(directory, unit.RelativePath);
            Assert.Equal($"{input.NamespaceRoot}.{directory}", type.NamespaceName);
            Assert.Same(declaration, type.DeclarationNode);
            Assert.Same(assembly, type.Assembly);
            Assert.Same(type, model.TypesByFQN[type.FullyQualifiedName]);
        }

        Assert.Empty(diagnostics.ToImmutableArray());
    }

    [Fact]
    public void EmptyNamespaceRootRemainsGlobalInsteadOfUsingTheAssemblyName()
    {
        var model = new Model();
        var assembly = model.AddSelfAssembly("Application");
        var diagnostics = new DiagnosticBag();
        var builder = new CompilationUnitBuilder(new BuilderContext(model, diagnostics, NullAmbientTypeProvider.Instance));
        var input = Unit("User", "", "", "GlobalType");

        Assert.NotNull(builder.Build(input));

        var unit = Assert.Single(assembly.CompilationUnits);
        Assert.Equal("", unit.RelativePath);
        Assert.Equal("", Assert.Single(unit.Types).NamespaceName);
        Assert.Contains("GlobalType", model.TypesByFQN.Keys);
        Assert.Empty(diagnostics.ToImmutableArray());
    }

    [Fact]
    public void AUnitRefusedForItsNamespaceShapeContributesNothingLaterStagesCanTripOver()
    {
        var model = new Model();
        var assembly = model.AddSelfAssembly("Application");
        var diagnostics = new DiagnosticBag();
        var context = new BuilderContext(model, diagnostics, NullAmbientTypeProvider.Instance);
        var input = Unit("""
            using Missing;
            namespace First { class Hidden { } }
            namespace Second;
            class Other { }
            """);

        Assert.Null(new CompilationUnitBuilder(context).Build(input));
        UsingValidation.Run(context);

        Assert.Equal("MIST0291", Assert.Single(diagnostics.ToImmutableArray()).Number.Value);
        Assert.Empty(assembly.CompilationUnits);
        Assert.Empty(model.TypesByFQN);
        Assert.Empty(model.Namespaces);
        Assert.Empty(context.PendingUsings);
    }

    [Fact]
    public void AFileScopedNamespaceInsideABlockIsRefusedWithoutDroppingTheRestOfTheUnit()
    {
        var model = new Model();
        var assembly = model.AddSelfAssembly("Application");
        var diagnostics = new DiagnosticBag();
        var input = Unit("""
            namespace Outer {
                namespace Inner;
                class Kept { }
            }
            """);

        Assert.NotNull(new CompilationUnitBuilder(new BuilderContext(model, diagnostics, NullAmbientTypeProvider.Instance)).Build(input));

        Assert.Equal("MIST0292", Assert.Single(diagnostics.ToImmutableArray()).Number.Value);
        Assert.Equal("Outer.Kept", Assert.Single(Assert.Single(assembly.CompilationUnits).Types).FullyQualifiedName);
    }

    [Theory]
    [InlineData("namespace Foo { public class A { } } var x = 1; namespace Baz { public class B { } } namespace Baz { public class C { } }", true, "Foo,Baz,Baz")]
    [InlineData("namespace Outer; namespace Inner { public class A { } } namespace Inner { namespace Deep { public class B { } } } var x = 1;", true, "Inner,Inner")]
    [InlineData("namespace Outer.Place; var x = 1; public class A { }", true, "")]
    [InlineData("var x = 1; public class A { }", true, "")]
    [InlineData("namespace Foo.Bar { public class A { } }", false, "Foo.Bar")]
    public void TheOutermostBlockNamespacesOfEveryFileAreRecordedByDeclaredNameInDeclarationOrder(
        string source, bool hasStatements, string blockNamespaces)
    {
        var model = new Model();
        var assembly = model.AddSelfAssembly("Probe");
        var diagnostics = new DiagnosticBag();
        var builder = new CompilationUnitBuilder(new BuilderContext(model, diagnostics, NullAmbientTypeProvider.Instance));
        var ast = ParsedSyntax.Parse(source, MistParser.WithPositions.ParseCompilationUnit);

        Assert.NotNull(builder.Build(new DriverUnit(new SourceText("fragment.mist", source), "Probe", "") { Ast = ast }));
        Assert.Empty(diagnostics.ToImmutableArray().Where(d => d.Severity == DiagnosticSeverity.Error));
        var unit = Assert.Single(assembly.CompilationUnits);
        Assert.Equal((hasStatements, blockNamespaces), (unit.HasTopLevelStatements, string.Join(",", unit.BlockNamespaces)));
    }

    private static DriverUnit Unit(string text)
    {
        var folder = Path.Combine(Root, "User");
        var source = new SourceText(Path.Combine(folder, "Shapes.mist"), text);
        return new DriverUnit(source, "UserRoot", folder)
        {
            Ast = ParsedSyntax.Parse(source, MistParser.WithPositions.ParseCompilationUnit),
        };
    }

    private static DriverUnit Unit(string project, string directory, string namespaceRoot, string typeName)
    {
        var folder = Path.Combine(Root, project);
        var source = new SourceText(Path.Combine(folder, directory, "Types.mist"), $"class {typeName} {{ }}");
        return new DriverUnit(source, namespaceRoot, folder)
        {
            Ast = ParsedSyntax.Parse(source, MistParser.WithPositions.ParseCompilationUnit),
        };
    }
}