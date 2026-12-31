using Mist.Common.Diagnostics;
using Mist.Common.Source;
using Mist.Generated;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Scaffolding;
using Mist.ProgramModel.Model.Scopes;
using Mist.Tests.Helpers;
using Model = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Tests.Construction;

[Trait("Tier", "2")]
public sealed class NamespaceShapeDecisionTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void EveryFileScopedNamespaceAfterTheFirstIsRefusedAndTheFileIsDropped(int count)
    {
        var f = new Shapes();
        var text = string.Concat(Enumerable.Range(0, count).Select(i => $"namespace N{i};\nusing System;\n"));

        var fileNamespace = f.Build(text);

        Assert.Null(fileNamespace);
        Assert.Equal(Enumerable.Range(1, count - 1).Select(i => ("MIST0290", i * 28, 13)), f.Findings());
        Assert.All(f.Diagnostics.Admitted, finding => Assert.Equal(DiagnosticSeverity.Error, finding.Severity));
        Assert.Empty(f.Model.Namespaces);
    }

    [Fact]
    public void AFileScopedNamespaceAfterABlockIsRefusedAtTheFileScopedDeclaration()
    {
        var f = new Shapes();

        var fileNamespace = f.Build("namespace First { }\nnamespace Second;");

        Assert.Null(fileNamespace);
        Assert.Equal([("MIST0291", 20, 17)], f.Findings());
        Assert.Equal(DiagnosticSeverity.Error, Assert.Single(f.Diagnostics.Admitted).Severity);
        Assert.Empty(f.Model.Namespaces);
    }

    [Fact]
    public void ABlockAfterAFileScopedNamespaceIsRefusedAtTheBlock()
    {
        var f = new Shapes();

        var fileNamespace = f.Build("namespace First;\nusing System;\nnamespace Second { }");

        Assert.Null(fileNamespace);
        Assert.Equal([("MIST0291", 31, 18)], f.Findings());
        Assert.Equal(DiagnosticSeverity.Error, Assert.Single(f.Diagnostics.Admitted).Severity);
        Assert.Empty(f.Model.Namespaces);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public void AFileScopedNamespaceAtAnyDepthInsideABlockIsRefusedWhereItIsWritten(int depth)
    {
        var f = new Shapes();
        var openings = string.Concat(Enumerable.Range(1, depth).Select(level => $"namespace B{level} {{ "));
        _ = f.Build(openings + "namespace Inner;" + new string('}', depth));

        Assert.Equal([("MIST0292", 15 * depth, 16)], f.Findings());
        Assert.Equal(DiagnosticSeverity.Error, Assert.Single(f.Diagnostics.Admitted).Severity);
    }

    [Fact]
    public void AFileScopedNamespaceInsideABlockOfAFileScopedFileIsRefusedButTheFileKeepsItsNamespace()
    {
        var f = new Shapes();

        var fileNamespace = f.Build("namespace A;\nnamespace B { namespace C; }");

        Assert.Equal([("MIST0292", 27, 12)], f.Findings());
        Assert.Equal(DiagnosticSeverity.Error, Assert.Single(f.Diagnostics.Admitted).Severity);
        Assert.Equal("A", fileNamespace);
        Assert.Contains("A.B", f.Model.Namespaces.Keys);
    }

    [Fact]
    public void OneFileScopedNamespaceFollowedByOtherItemsIsTheFilesNamespace()
    {
        var f = new Shapes();

        var source = new SourceText("shapes.mist", """
            using System;
            namespace Only;
            namespace Inner { }
            using System;
            """);
        var ast = ParsedSyntax.Parse(source, MistParser.WithPositions.ParseCompilationUnit);
        ast.Items = [new UsingItemTopLevelItemNode { UsingDeclaration = ast.Usings[0] }, .. ast.Items];
        ast.Usings = [];

        var fileNamespace = f.Build(source, ast);

        Assert.Equal("Only", fileNamespace);
        Assert.Empty(f.Diagnostics.Admitted);
        Assert.Equal(["Only.Inner"], f.Model.Namespaces.Keys);
    }

    [Fact]
    public void SeveralBlocksWithNestedBlocksLeaveTheInferredNamespace()
    {
        var f = new Shapes();

        var fileNamespace = f.Build("""
            namespace A { namespace B { } }
            using System;
            namespace A { }
            namespace C { }
            """);

        Assert.Equal("Inferred", fileNamespace);
        Assert.Empty(f.Diagnostics.Admitted);
        Assert.Equal(["A", "A.B", "C"], f.Model.Namespaces.Keys.Order());
    }

    private sealed class Shapes
    {
        public Model Model { get; } = new();
        public DiagnosticBag Diagnostics { get; } = new();
        private readonly BuilderContext context;

        public Shapes()
        {
            context = new BuilderContext(Model, Diagnostics, NullAmbientTypeProvider.Instance);
            _ = Model.AddSelfAssembly("Test");
        }

        public string? Build(string text)
        {
            var source = new SourceText("shapes.mist", text);
            var ast = ParsedSyntax.Parse(source, MistParser.WithPositions.ParseCompilationUnit);
            return Build(source, ast);
        }

        public string? Build(SourceText source, CompilationUnitNode ast)
        {
            var file = new FileScope(context.ScopeFor(Model.SelfAssembly!), Model, Diagnostics);
            return new NamespaceBuilder(context).Build(file, ast, source, "Inferred", "/project");
        }

        public (string, int, int)[] Findings()
        {
            return [.. Diagnostics.Admitted.Select(finding =>
            {
                var range = Assert.IsType<SourceRange>(finding.Location);
                return (finding.Number.Value, range.Offset, range.Length);
            })];
        }
    }
}