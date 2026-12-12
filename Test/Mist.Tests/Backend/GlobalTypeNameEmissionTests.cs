using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class GlobalTypeNameEmissionTests
{
    private static readonly MistAssembly Source = new("Probe", MistAssemblyKind.Self);

    [Theory]
    [InlineData("app", "W", "global::app.W")]
    [InlineData("app.core", "W", "global::app.core.W")]
    [InlineData("fixed.event", "W", "global::@fixed.@event.W")]
    [InlineData("", "W", "global::W")]
    public void DeclaredTypeIsRooted(string namespaceName, string name, string expected)
    {
        var type = new ClassType(name, namespaceName, null, null, null) { Assembly = Source };

        Assert.Equal(expected, TypeNameEmitter.Emit(type));
    }

    [Fact]
    public void ConstructedNestedTypeIsRootedThroughItsEnclosingType()
    {
        var outer = new ClassType("Outer<>", "app.core", null, null, null) { Assembly = Source };
        var inner = new ClassType("Inner", "app.core", null, outer, null) { Assembly = Source };
        var argument = new ClassType("Argument", "app", null, null, null) { Assembly = Source };
        var closedOuter = new ConstructedType(outer, [argument]);
        var closedInner = new ConstructedType(inner, [], closedOuter);

        Assert.Equal("global::app.core.Outer<global::app.Argument>.Inner", TypeNameEmitter.Emit(closedInner));
    }

    [Fact]
    public void AmbientTypeIsRooted()
    {
        var type = new ClassType("Console", "System", null, null, null) { Assembly = MistAssembly.Ambient };

        Assert.Equal("global::System.Console", TypeNameEmitter.Emit(type));
    }
}