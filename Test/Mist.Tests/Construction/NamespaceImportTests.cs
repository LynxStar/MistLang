using System.Reflection;
using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Construction.Scaffolding;
using Mist.Tests.Helpers;
using Model = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Tests.Construction;

public sealed class NamespaceImportTests
{
    [Theory]
    [Trait("Tier", "1")]
    [InlineData("Root", "Root")]
    [InlineData("Root . Child . Leaf", "Root.Child.Leaf")]
    public void OnlyIdentifierLexemesContributeToAName(string text, string expected)
    {
        var name = ParsedSyntax.Parse(text, MistParser.WithPositions.ParseQualifiedIdentifier);
        Assert.Equal(expected, QualifiedNameHelper.Build(name));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void SelectedHelpersCollectOnlyImmediateBlocksUnderTheFileNamespace()
    {
        var target = typeof(NamespaceImportTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ProgramModelTarget").Value;
        Assert.All(
            [typeof(QualifiedNameHelper), typeof(BlockNamespaceName), typeof(PendingUsing), typeof(NamespaceImports)],
            type => Assert.Equal(target, type.Assembly.GetName().Name));

        var ast = ParsedSyntax.ParseFileOrFail("""
            namespace File;
            namespace Z . First { namespace Ignore { } }
            class Other { }
            namespace A { }
            namespace Z.First { }
            """, "probe.mist");

        Assert.Equal<string>(["Z.First", "A", "Z.First"], BlockNamespaceName.DeclaredIn(ast));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void LateRegistrationPrecedesValidationAndOnlyGlobalMissesAreDeduplicatedPerAssembly()
    {
        var model = new Model();
        var bag = new DiagnosticBag();
        var context = new BuilderContext(model, bag, NullAmbientTypeProvider.Instance);
        var self = model.AddSelfAssembly("Root", ["Later", "Lost", "Other", "lost", "Lost", "Later"]);
        var library = model.AddReferenceAssembly("Lib", "/lib/mist.toml", ["Lost"]);
        var scope = context.ScopeFor(self);
        var ast = ParsedSyntax.ParseFileOrFail("using Lost;\nusing Later;\nusing Lost;", "probe.mist");
        foreach(var directive in ast.Usings)
        {
            context.PendingUsings.Add(new PendingUsing(directive, QualifiedNameHelper.Build(directive.Name)));
        }

        var later = model.GetOrAddNamespace("Later.Child");
        _ = model.GetOrAddNamespace("Other");
        UsingValidation.Run(context);

        var reports = bag.Admitted;
        Assert.Equal(["MIST0293", "MIST0293", "MIST0294", "MIST0294", "MIST0294"], reports.Select(d => d.Number.Value));
        Assert.Equal(1, reports[0].Position().Start.Line);
        Assert.Equal(3, reports[1].Position().Start.Line);
        Assert.Contains("'Lost' in project 'Root'", reports[2].Message);
        Assert.Contains("'lost' in project 'Root'", reports[3].Message);
        Assert.Contains("'Lost' in project 'Lib'", reports[4].Message);
        Assert.Same(later, model.Namespaces["Later.Child"]);
        Assert.Equal<string>(["Later", "Other", "Later"], self.GlobalUsings);
        Assert.Equal<string>(["Later", "Other"], scope.Imports);
        Assert.Empty(library.GlobalUsings);
    }
}