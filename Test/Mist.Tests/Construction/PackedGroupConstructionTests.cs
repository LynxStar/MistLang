using Mist.Common.Diagnostics;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Construction;

[Trait("Tier", "2")]
public sealed class PackedGroupConstructionTests
{
    private readonly BindingFragments f = new();

    [Fact]
    public void AGroupIsOneHiddenFieldAndAPropertyForEachPackedField()
    {
        var holder = Build("packed(UInt32) { public Boolean Ready; reserved 3; Int32 Level : 4 = 2; } public Int32 Count;");

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        var group = Assert.Single(holder.PackedGroups);
        Assert.Equal(["__packed0_Holder", "Count"], holder.FieldsList.Select(field => field.Name));
        Assert.Same(group.Storage, holder.FieldsList[0]);
        Assert.Equal("UInt32", group.Storage.Type.Name);
        Assert.Equal(Accessibility.Private, group.Storage.Modifiers.Accessibility);
        Assert.True(PackedGroups.IsStorage(group.Storage));
        Assert.False(PackedGroups.IsStorage(holder.FieldsList[1]));

        Assert.Equal(["Ready", "Level"], holder.PropertiesList.Select(property => property.Name));
        Assert.Equal([holder.PropertiesList[0], null, holder.PropertiesList[1]], group.Entries.Select(entry => entry.Field));
        Assert.Equal([null, null, 4], group.Entries.Select(entry => entry.Width));
        Assert.Equal([0, 3, 0], group.Entries.Select(entry => entry.Reserved));
        Assert.All(holder.PropertiesList, property =>
        {
            Assert.NotNull(property.Packed);
            Assert.True(property.Getter!.IsAuto);
            Assert.True(property.Setter!.IsAuto);
            Assert.False(property.HasBackingStorage);
        });
        Assert.Equal(Accessibility.Public, holder.PropertiesList[0].Modifiers.Accessibility);
        Assert.Equal(Accessibility.Private, holder.PropertiesList[1].Modifiers.Accessibility);
        Assert.Null(holder.PropertiesList[0].Initializer);
        Assert.NotNull(holder.PropertiesList[1].Initializer);
    }

    [Fact]
    public void EachGroupHasItsOwnStorage()
    {
        var holder = Build("packed(Byte) { Boolean A; } packed(Int64) { Boolean B; }");

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        Assert.Equal(["__packed0_Holder", "__packed1_Holder"], holder.FieldsList.Select(field => field.Name));
        Assert.Equal(["Byte", "Int64"], holder.PackedGroups.Select(group => group.Storage.Type.Name));
    }

    [Fact]
    public void NoNameInSourceReachesTheStorage()
    {
        var holder = Build("packed(Byte) { Boolean A; }");

        _ = Assert.IsType<NotFoundResult>(TypeMemberLookup.Find(holder, LookupRequest.Member("__packed0_Holder", MemberVisibility.InstanceOnly, null)));
        _ = Assert.IsType<PropertyResult>(TypeMemberLookup.Find(holder, LookupRequest.Member("A", MemberVisibility.InstanceOnly, null)));
    }

    [Fact]
    public void AModifierAPackedFieldCannotTakeIsKeptForTheRuleAndLeftOffTheMember()
    {
        var holder = Build("packed(Byte) { public static Boolean A; readonly Boolean B; owned Boolean C; }");

        var group = Assert.Single(holder.PackedGroups);
        Assert.Equal([["static"], ["readonly"], ["owned"]], group.Entries.Select(entry => entry.Refused));
        Assert.All(holder.PropertiesList, property => Assert.False(property.Modifiers.IsStatic || property.Modifiers.IsReadonly || property.Modifiers.IsOwned));
    }

    [Theory]
    [InlineData("pack(Byte) { Boolean A; }", "'pack(...) { ... }' is not a member. A group of fields that share storage is written 'packed(type) { ... }', and a constructor names each of its parameters.")]
    [InlineData("Holder(Int32) { }", "'Holder(...) { ... }' is not a member. A group of fields that share storage is written 'packed(type) { ... }', and a constructor names each of its parameters.")]
    public void AnotherWordInPlaceOfPackedIsRefusedAndNothingIsBuilt(string member, string message)
    {
        var holder = Build(member);

        var diagnostic = Assert.Single(f.Diagnostics.ToImmutableArray());
        Assert.Equal("MIST0730", diagnostic.Number.Value);
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Equal(message, diagnostic.Message);
        Assert.Equal(17, diagnostic.Position().Start.Column);
        Assert.Empty(holder.PackedGroups);
        Assert.Empty(holder.FieldsList);
    }

    [Fact]
    public void AnotherWordInPlaceOfReservedIsRefusedAndTheFieldsAroundItAreBuilt()
    {
        var holder = Build("packed(Byte) { Boolean A; gap 3; Boolean B; }");

        var diagnostic = Assert.Single(f.Diagnostics.ToImmutableArray());
        Assert.Equal("MIST0731", diagnostic.Number.Value);
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Equal("'gap 3;' is not a packed field. Bits that no field takes are written 'reserved 3;'.", diagnostic.Message);
        Assert.Equal(43, diagnostic.Position().Start.Column);
        Assert.Equal(["A", "B"], holder.PropertiesList.Select(property => property.Name));
    }

    [Fact]
    public void AFieldOfATypeNamedReservedIsAPackedField()
    {
        var holder = Build("packed(Byte) { reserved Int32; }");

        Assert.Equal("Int32", Assert.Single(holder.PropertiesList).Name);
        Assert.Contains(f.Diagnostics.ToImmutableArray(), diagnostic => diagnostic.Message.Contains("reserved", StringComparison.Ordinal));
    }

    private StructType Build(string members)
    {
        var body = PackedGroupSyntax.Struct($"struct Holder {{ {members} }}");
        var holder = new StructType("Holder", "Probe", f.Types, null, body);
        new ConcreteTypeBuilder(f.Builder, f.Builder.Resolver).Build(holder);
        return holder;
    }
}