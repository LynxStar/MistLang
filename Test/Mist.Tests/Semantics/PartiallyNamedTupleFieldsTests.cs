using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class PartiallyNamedTupleFieldsTests
{
    [Fact]
    public void OnlyTheNamedElementAddsAnAliasAlongsideAllPositionalFields()
    {
        var count = new StructType("Count", "Probe", null, null, null);
        var text = new ClassType("Text", "Probe", null, null, null);
        var flag = new StructType("Flag", "Probe", null, null, null);
        var tuple = new NamedTupleType(new TupleType([count, text, flag]), [null, "label", null]);

        Assert.Collection(tuple.Fields,
            field => AssertField(field, "Item1", count),
            field => AssertField(field, "Item2", text),
            field => AssertField(field, "Item3", flag),
            field => AssertField(field, "label", text));
    }

    private static void AssertField(Field field, string name, IMistType type)
    {
        Assert.Equal(name, field.Name);
        Assert.Same(type, field.Type);
    }
}