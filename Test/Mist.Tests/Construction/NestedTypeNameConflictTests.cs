using Mist.Common.Diagnostics;
using Mist.Common.Source;
using Mist.Generated;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Scaffolding;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Model.Scopes;
using Mist.Tests.Helpers;
using Model = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Tests.Construction;

[Trait("Tier", "2")]
public sealed class NestedTypeNameConflictTests
{
    [Fact]
    public void AClassNamedLikeItsParentsParameterIsRefusedOnceAtItsOwnDeclaration()
    {
        var refusal = Assert.Single(Build("class Holder<T> { class T { } }"));

        Assert.Equal("MIST0700", refusal.Number.Value);
        Assert.Equal(19, refusal.Position().Start.Column);
        Assert.Contains("'T' of 'Holder'", refusal.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AnEnumNamedLikeItsParentsParameterIsRefusedAtItsOwnDeclaration()
    {
        var refusal = Assert.Single(Build("class Holder<T> { enum T { } }"));

        Assert.Equal(("MIST0700", 19), (refusal.Number.Value, refusal.Position().Start.Column));
    }

    [Fact]
    public void AClassNamedLikeAnOuterAncestorsParameterShadowsIt()
    {
        Assert.Empty(Build("class Holder<T> { class Middle { class T { } } }"));
    }

    private static IReadOnlyList<Diagnostic> Build(string text)
    {
        var model = new Model();
        var diagnostics = new DiagnosticBag();
        var context = new BuilderContext(model, diagnostics, NullAmbientTypeProvider.Instance);
        var self = model.AddSelfAssembly("Test");
        var file = new FileScope(context.ScopeFor(self), model, diagnostics);
        var source = new SourceText("", text);
        var unit = ParsedSyntax.Parse(source, MistParser.WithPositions.ParseCompilationUnit);
        var fileNamespace = Assert.IsType<string>(new NamespaceBuilder(context).Build(file, unit, source, "Probe", "/project"));

        _ = new TypeBuilder(context).Build(file, fileNamespace, unit, self);
        return diagnostics.ToImmutableArray();
    }
}