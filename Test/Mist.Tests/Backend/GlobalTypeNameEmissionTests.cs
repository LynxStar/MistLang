using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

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

    [Theory]
    [InlineData("Console", "global::System.Console")]
    [InlineData("Math", "global::System.Math")]
    public void IntrinsicTypeIsRooted(string name, string expected)
    {
        var type = new ClassType(name, "Standard", null, null, null)
        {
            Assembly = new MistAssembly(MistAssembly.StandardName, MistAssemblyKind.Standard),
            Modifiers = new MemberModifiers { IsIntrinsic = true },
        };

        Assert.Equal(expected, TypeNameEmitter.Emit(type));
    }

    [Fact]
    public void AConstructionWithNoUnknownKeepsItsArguments()
    {
        var definition = new ClassType("MyList<>", "Probe", null, null, null) { Assembly = Source };
        var type = new ConstructedType(definition, [new HandBuiltModel().Type("Int32")]);

        Assert.Equal("global::Probe.MyList<int>", TypeNameEmitter.Emit(type));
    }
}