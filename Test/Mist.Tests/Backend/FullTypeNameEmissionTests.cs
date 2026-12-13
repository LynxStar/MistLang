using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class FullTypeNameEmissionTests
{
    private static readonly MistAssembly Source = new("Probe", MistAssemblyKind.Self);

    [Theory]
    [InlineData("app", "W", "app.W")]
    [InlineData("app.core", "W", "app.core.W")]
    [InlineData("fixed.event", "W", "@fixed.@event.W")]
    [InlineData("", "W", "W")]
    public void ADeclaredTypeOutsideAFileIsNamedInFull(string namespaceName, string name, string expected)
    {
        var type = new ClassType(name, namespaceName, null, null, null) { Assembly = Source };

        Assert.Equal(expected, TypeNameEmitter.Emit(type));
    }

    [Fact]
    public void ADeclaredTypeInAFileIsAMarkerForItsNamespaceAndName()
    {
        var type = new ClassType("W", "app.core", null, null, null) { Assembly = Source };

        string spelled;
        using(TypeNames.Defer())
        {
            spelled = TypeNameEmitter.Emit(type);
        }

        Assert.True(TypeReference.TryDecode(spelled, 0, out var reference, out var length));
        Assert.Equal((new TypeReference("app.core", "W"), spelled.Length), (reference, length));
    }

    [Fact]
    public void AConstructedNestedTypeIsNamedThroughItsEnclosingType()
    {
        var outer = new ClassType("Outer<>", "app.core", null, null, null) { Assembly = Source };
        var inner = new ClassType("Inner", "app.core", null, outer, null) { Assembly = Source };
        var argument = new ClassType("Argument", "app", null, null, null) { Assembly = Source };
        var closedOuter = new ConstructedType(outer, [argument]);
        var closedInner = new ConstructedType(inner, [], closedOuter);

        Assert.Equal("app.core.Outer<app.Argument>.Inner", TypeNameEmitter.Emit(closedInner));
    }

    [Fact]
    public void AnAmbientTypeIsNamedInFull()
    {
        var type = new ClassType("Console", "System", null, null, null) { Assembly = MistAssembly.Ambient };

        Assert.Equal("System.Console", TypeNameEmitter.Emit(type));
    }

    [Theory]
    [InlineData("Console", "System.Console")]
    [InlineData("Math", "System.Math")]
    public void AnIntrinsicTypeIsNamedAsItsClrType(string name, string expected)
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
        IMistType type = new ConstructedType(definition, [new HandBuiltModel().Type("Int32")]);

        Assert.Equal("Probe.MyList<int>", TypeNameEmitter.Emit(type));
    }
}