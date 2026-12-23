using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

// abstract ISource { type Item; }   class Words : ISource { type Item = string; }
[Trait("Tier", "1")]
public sealed class EmptySlotOptionalTests
{
    private readonly HandBuiltModel built = new();
    private readonly AbstractType source = new("ISource", "Probe", new Scope(null), null, null);
    private readonly TypeSlot item;

    public EmptySlotOptionalTests()
    {
        item = new TypeSlot("Item", 0, source.Scope, source);
        source.TypeSlotsList.Add(item);
    }

    [Theory]
    [InlineData("default(Item)!")]
    [InlineData("default(Item)!", "String")]
    [InlineData("null", "Point")]
    [InlineData("null", "String", "Point")]
    public void AnEmptyOptionalOfASlot_IsTheSlotsDefaultOnlyWhereEveryFillerIsAReference(string expected, params string[] fillers)
    {
        using var scope = EmptySlotOptionals.Enter(fillers.Select(filler => Filling(filler == "Point" ? HandBuiltModel.Struct(filler) : built.Type(filler))));

        Assert.Equal(expected, EmptySlotOptionals.Spelled(Optional(item)));
    }

    [Fact]
    public void AFillerThatIsAnUnconstrainedParameterOrAnOptional_IsNoReference()
    {
        var open = new TypeParameter("T", 0, new Scope(null), null);

        foreach(var filler in new IMistType[] { open, Optional(built.Type("String")) })
        {
            using var scope = EmptySlotOptionals.Enter([Filling(filler)]);

            Assert.Equal("null", EmptySlotOptionals.Spelled(Optional(item)));
        }
    }

    [Theory]
    [InlineData(TypeParameterConstraintKind.Class)]
    [InlineData(TypeParameterConstraintKind.Struct)]
    public void AnOptionalCSharpCanSpell_KeepsNull(TypeParameterConstraintKind kind)
    {
        item.ConstraintsList.Add(new KeywordConstraint(kind));
        using var scope = EmptySlotOptionals.Enter([]);

        Assert.Equal("null", EmptySlotOptionals.Spelled(Optional(item)));
        Assert.Equal("null", EmptySlotOptionals.Spelled(Optional(built.Type("String"))));
    }

    private UnionType Optional(IMistType type)
    {
        return new UnionType([type, built.Type("Void")]);
    }

    private ClassType Filling(IMistType filler)
    {
        var conformer = HandBuiltModel.Class("Words");
        conformer.BaseAbstractTypes.Add(source);
        conformer.NestedTypes.Add(new TypeAlias("Item", "Probe", conformer.Scope, conformer, null!) { AliasedType = filler });
        return conformer;
    }
}