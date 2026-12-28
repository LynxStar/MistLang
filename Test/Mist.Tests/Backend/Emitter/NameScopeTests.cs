using Mist.Backends.CSharpTranspiler.Emitter.Printing;
using Mist.Backends.CSharpTranspiler.Emitter.Storage;
using Mist.ProgramModel.Model.Enums;

namespace Mist.Tests.Backend.Emitter;

[Trait("Tier", "1")]
public sealed class NameScopeTests
{
    [Theory]
    [InlineData("App.Views", "Panel", "Panel")]
    [InlineData("App", "Model", "Model")]
    [InlineData("App.Data", "Row", "Data.Row")]
    [InlineData("App", "Row", "App.Row")]
    [InlineData("System", "DateTime", "global::System.DateTime")]
    [InlineData("Library", "Client", "Library.Client")]
    public void ShortestPathSkipsShadowedPrefixes(string space, string name, string expected)
    {
        var scope = new NameScope(Owner(), ["App.Views.Row", "App.System"]);

        Assert.Equal(expected, scope.Binding(new CsNamed(space, name), false));
    }

    [Fact]
    public void AFieldHidesAStaticReceiverButLeavesTypePositionsAlone()
    {
        var name = new CsNamed("App.Views", "Panel");
        var owner = Owner() with { Fields = [new CsField(Accessibility.Public, false, false, name, "Panel", null)] };
        var scope = new NameScope(owner, ["App.Views.Panel"]);

        Assert.Equal("Views.Panel", scope.Binding(name, true));
        Assert.Equal("Panel", scope.Binding(name, false));
    }

    private static CsDeclaration Owner()
    {
        return new CsDeclaration(new CsNamed("App.Views", "Screen"), Accessibility.Public, CsKind.Class, false, false, [], [], []);
    }
}