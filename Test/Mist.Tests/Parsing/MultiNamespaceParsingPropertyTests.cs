// Feature: inferred-namespaces, Property 5: Multi-Namespace Parsing
// **Validates: Requirements 4.1, 4.2, 4.5, 4.6**

using FsCheck;
using FsCheck.Xunit;
using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.Tests.Generators;
using Mist.Tests.Helpers;

namespace Mist.Tests.Parsing;

[Trait("Tier", "2")]
public class MultiNamespaceParsingPropertyTests
{
    [Property(Arbitrary = new[] { typeof(MistMultiNamespaceGenerator) }, MaxTest = 100)]
    public bool MultiNamespaceSource_ParsesWithoutErrors(
        MultiNamespaceSource input)
    {
        var result = ParsedSyntax.ParseFile(input.Source, "test.mist").Result;

        if(result.Root is not CompilationUnitNode)
        {
            return false;
        }

        var parseErrors = result.Diagnostics
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .ToList();

        return parseErrors.Count == 0;
    }

    [Property(Arbitrary = new[] { typeof(MistMultiNamespaceGenerator) }, MaxTest = 100)]
    public bool MixedNamespaces_ParsesWithoutErrors(
        MixedNamespaceSource input)
    {
        var result = ParsedSyntax.ParseFile(input.Source, "test.mist").Result;

        if(result.Root is not CompilationUnitNode)
        {
            return false;
        }

        var parseErrors = result.Diagnostics
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .ToList();

        return parseErrors.Count == 0;
    }

    [Property(Arbitrary = new[] { typeof(MistMultiNamespaceGenerator) }, MaxTest = 100)]
    public bool ParsedItems_AreValidTopLevelItems(
        MultiNamespaceSource input)
    {
        var result = ParsedSyntax.ParseFile(input.Source, "test.mist").Result;

        if(result.Root is not CompilationUnitNode cu)
        {
            return true; // vacuously true if parse fails
        }

        foreach(var item in cu.Items)
        {
            if(item is not (NamespaceItemTopLevelItemNode or TypeItemTopLevelItemNode))
            {
                return false;
            }
        }

        return true;
    }

    [Fact]
    public void EmptySource_ParsesWithoutErrors()
    {
        var result = ParsedSyntax.ParseFile("", "test.mist").Result;
        Assert.NotNull(result);
        Assert.NotNull(result.Root);
        _ = Assert.IsType<CompilationUnitNode>(result.Root);
        Assert.Empty(result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error));

        var cu = (CompilationUnitNode)result.Root;
        Assert.Empty(cu.Items);
        Assert.Empty(cu.Usings);
    }

    [Theory]
    [InlineData("namespace MyApp;\nclass Program { }")]
    [InlineData("namespace MyApp {\n    class Program { }\n}")]
    public void SingleNamespace_ParsesCorrectly(string source)
    {
        var result = ParsedSyntax.ParseFile(source, "test.mist").Result;

        Assert.NotNull(result.Root);
        _ = Assert.IsType<CompilationUnitNode>(result.Root);
        Assert.Empty(result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error));

        var cu = (CompilationUnitNode)result.Root;
        Assert.True(cu.Items.Length >= 1);
    }

    [Fact]
    public void MultipleNamespaces_ParseCorrectly()
    {
        var source = @"
namespace First;
class A { }

namespace Second {
    class B { }
}

class C { }
";
        var result = ParsedSyntax.ParseFile(source, "test.mist").Result;

        Assert.NotNull(result.Root);
        _ = Assert.IsType<CompilationUnitNode>(result.Root);
        Assert.Empty(result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error));

        var cu = (CompilationUnitNode)result.Root;
        // The file-scoped namespace consumes all subsequent items as its body,
        // including the block namespace.
        Assert.True(cu.Items.Length >= 1,
            $"Expected at least 1 item (file-scoped namespace), got {cu.Items.Length}");

        var nsItem = Assert.IsType<NamespaceItemTopLevelItemNode>(cu.Items[0]);
        var fileScopedNs = Assert.IsType<FileScopedNamespaceNamespaceDeclarationNode>(nsItem.NamespaceDeclaration);
        Assert.Equal(3, fileScopedNs.Body.Length);
    }

    [Fact]
    public void TypesOnly_ParsesCorrectly()
    {
        var source = "class A { }\nstruct B { }\nabstract IC { }";
        var result = ParsedSyntax.ParseFile(source, "test.mist").Result;

        Assert.NotNull(result.Root);
        _ = Assert.IsType<CompilationUnitNode>(result.Root);
        Assert.Empty(result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error));

        var cu = (CompilationUnitNode)result.Root;
        Assert.Equal(3, cu.Items.Length);
        Assert.All(cu.Items, item => Assert.IsType<TypeItemTopLevelItemNode>(item));
    }
}