using Mist.Backends.CSharpTranspiler.Emitter.Storage;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend.Emitter.Storage;

[Trait("Tier", "1")]
public sealed class SuppliedTypeStorageTests
{
    private static readonly CsNamed Owner = new("Test", "Outer");
    private static readonly ClassType Outer = HandBuiltModel.Class("Outer");

    public static TheoryData<string> Shapes => ["class", "struct", "enum"];

    [Theory]
    [MemberData(nameof(Shapes))]
    public void AReferencedNestedTypeIsSpelledThroughItsOwner(string shape)
    {
        var result = SuppliedTypes.Nested(Inner(shape, Outer, MistAssembly.Ambient), type => type == Outer ? Owner : new CsVoid());

        Assert.NotNull(result);
        Assert.Same(Owner, result.Owner);
        Assert.Equal("Inner", result.Name);
        Assert.Empty(result.Arguments);
    }

    [Fact]
    public void ATopLevelOrMistTypeIsNotSpelledThroughAnOwner()
    {
        Assert.Null(SuppliedTypes.Nested(Inner("class", null, MistAssembly.Ambient), _ => Owner));
        Assert.Null(SuppliedTypes.Nested(Inner("class", Outer, new MistAssembly("App", MistAssemblyKind.Self)), _ => Owner));
    }

    private static IMistType Inner(string shape, MistType? declaringType, MistAssembly assembly)
    {
        return shape switch
        {
            "class" => new ClassType("Inner", "Test", null, declaringType, null) { Assembly = assembly },
            "struct" => new StructType("Inner", "Test", null, declaringType, null) { Assembly = assembly },
            _ => new EnumType("Inner", "Test", null, declaringType, null) { Assembly = assembly },
        };
    }
}