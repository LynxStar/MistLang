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
public sealed class UnitRegistrationTests
{
    private readonly Model model = new();
    private readonly DiagnosticBag diagnostics = new();
    private readonly BuilderContext context;
    private readonly CompilationUnitBuilder builder;

    public UnitRegistrationTests()
    {
        context = new BuilderContext(model, diagnostics, NullAmbientTypeProvider.Instance);
        builder = new CompilationUnitBuilder(context);
    }

    [Theory]
    [InlineData("unparsed", "ICE: unit 'Work.mist' has no parsed compilation root.")]
    [InlineData("standard", "ICE: a stdlib unit was processed but the compilation did not report loading the standard library.")]
    [InlineData("self", "ICE: a compilation unit was processed before the self assembly was established.")]
    [InlineData("reference", "ICE: unit 'Work.mist' cites referenced project 'Lib/mist.toml', which is absent from the compilation's project list.")]
    public void AUnitWithoutARootOrItsAssemblyStopsBeforeAnyEffect(string missing, string message)
    {
        var unit = Unit("using Missing; class Work { } extension(Work self) { }") with
        {
            IsStdlib = missing == "standard",
            OriginProjectPath = missing == "reference" ? "Lib/mist.toml" : null,
        };

        var failure = Assert.Throws<InvalidOperationException>(() => builder.Build(missing == "unparsed" ? unit with { Ast = null } : unit));

        Assert.Equal(message, failure.Message);
        Assert.Empty(model.Namespaces);
        Assert.Empty(model.TypesByFQN);
        Assert.Empty(context.PendingUsings);
        Assert.Empty(context.PendingExtensions);
    }

    [Fact]
    public void EachUnitOwnsOnlyTheExtensionsItsOwnWalkStashed()
    {
        var self = model.AddSelfAssembly("App");
        var standard = model.AddStandardAssembly();

        Assert.NotNull(builder.Build(Unit("extension(A self) { } namespace Inner { extension(B self) { } }")));
        Assert.Null(builder.Build(Unit("namespace One; namespace Two; extension(Refused self) { }")));
        Assert.NotNull(builder.Build(Unit("extension(C self) { }") with { IsStdlib = true }));

        var first = Assert.Single(self.CompilationUnits);
        var second = Assert.Single(standard.CompilationUnits);
        Assert.Collection(context.PendingExtensions,
            pending => Assert.Equal((first, self, "Root"), (pending.Unit, pending.Assembly, pending.NamespaceName)),
            pending => Assert.Equal((first, self, "Inner"), (pending.Unit, pending.Assembly, pending.NamespaceName)),
            pending => Assert.Equal((second, standard, "Root"), (pending.Unit, pending.Assembly, pending.NamespaceName)));
    }

    [Fact]
    public void AUnitKeepsItsImportsInWrittenOrderAfterTheScopeChanges()
    {
        var self = model.AddSelfAssembly("App");

        var scope = Assert.IsType<ProgramModel.Model.Scopes.FileScope>(builder.Build(Unit("using Zeta; using Alpha.Beta; class Work { }")));
        scope.DeclareImport("Later");

        Assert.Equal(["Zeta", "Alpha.Beta"], Assert.Single(self.CompilationUnits).Usings.AsEnumerable());
    }

    [Fact]
    public void ABlockResolvesItsReceiverThroughItsOwnParametersAndCountsWithinItsUnit()
    {
        var self = model.AddSelfAssembly("App");
        Assert.NotNull(builder.Build(Unit("class Box<T> { } <T> extension(T self) { } extension(Work self) { } class Work { }")));
        context.PendingExtensions.Add(new PendingExtension(
            ParsedSyntax.Parse("extension(Work self) { }", MistParser.WithPositions.ParseExtensionBlockDeclaration),
            context.PendingExtensions[0].DeclaringScope,
            "Elsewhere"));

        new ExtensionBuilder(context, context.Resolver).BuildAll();

        var unit = Assert.Single(self.CompilationUnits);
        Assert.Equal(["TExtensions_Work_0", "WorkExtensions_Work_1"], unit.Extensions.Select(block => block.CarrierName));
        Assert.Same(Assert.Single(unit.Extensions[0].TypeParametersList), unit.Extensions[0].ResolvedReceiverType);
        Assert.All(unit.Extensions, block => Assert.Same(block.ResolvedReceiverType, block.Receiver!.Type));
        var detached = Assert.Single(Assert.Single(model.Namespaces["Elsewhere"].Extensions).Value);
        Assert.Equal(("WorkExtensions_X_0", null), (detached.CarrierName, detached.Assembly));
        Assert.Same(model.TypesByFQN["Root.Work"], detached.ResolvedReceiverType);
        Assert.Empty(diagnostics.ToImmutableArray());
    }

    private static DriverUnit Unit(string text)
    {
        var source = new SourceText("Work.mist", text);
        return new DriverUnit(source, "Root", "") { Ast = ParsedSyntax.Parse(source, MistParser.WithPositions.ParseCompilationUnit) };
    }
}