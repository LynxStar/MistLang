using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Construction;

[Trait("Tier", "1")]
public sealed class PackedStorageNameTests
{
    [Theory]
    [InlineData("S", "First", "S", "Second")]
    [InlineData("Box", "Probe", "Box<>", "Probe")]
    [InlineData("Box<>", "Probe", "Box<,>", "Probe")]
    [InlineData("B_C", "A", "C", "A.B")]
    [InlineData("B_C", "A", "C", "A_B")]
    [InlineData("S", "my-app", "S", "my.app")]
    public void TwoStructsNeverShareAStorageName(string name, string space, string otherName, string otherSpace)
    {
        var one = PackedGroupBuilder.StorageName(Struct(name, space), 0);
        var other = PackedGroupBuilder.StorageName(Struct(otherName, otherSpace), 0);

        Assert.NotEqual(one, other);
    }

    [Fact]
    public void ANestedStructIsNamedApartFromItsOuterStructAndFromItsNamesake()
    {
        var outer = Struct("Outer", "Probe");
        var inner = new StructType("Outer", "Probe", new Scope(null), outer, null);
        var namesake = new StructType("Outer", "Probe", new Scope(null), Struct("Other", "Probe"), null);

        Assert.Equal(3, new[] { outer, inner, namesake }.Select(owner => PackedGroupBuilder.StorageName(owner, 0)).Distinct().Count());
    }

    [Fact]
    public void EachGroupOfOneStructHasItsOwnName()
    {
        var owner = Struct("S", "Probe");

        Assert.NotEqual(PackedGroupBuilder.StorageName(owner, 0), PackedGroupBuilder.StorageName(owner, 1));
        Assert.NotEqual(PackedGroupBuilder.StorageName(owner, 1), PackedGroupBuilder.StorageName(owner, 11));
    }

    [Theory]
    [InlineData("S", "Probe")]
    [InlineData("Box<,>", "First.Second")]
    [InlineData("__packed0_S", "")]
    public void TheNameIsOneNoSourceCanWrite(string name, string space)
    {
        var storage = PackedGroupBuilder.StorageName(Struct(name, space), 0);

        Assert.StartsWith(PackedGroupBuilder.Mark, storage, StringComparison.Ordinal);
        Assert.Contains(storage, character => character != '_' && !char.IsAsciiLetterOrDigit(character));
        Assert.All(storage, character => Assert.True(character == '_' || char.IsLetterOrDigit(character)));
    }

    private static StructType Struct(string name, string space)
    {
        return new StructType(name, space, new Scope(null), null, null);
    }
}