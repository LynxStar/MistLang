using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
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
        var holder = Build(Group("UInt32", Field("Boolean", "Ready", modifiers: Public()), Gap("reserved", "3"), Field("Int32", "Level", "4", initialized: true)));
        holder.FieldsList.Add(new Field("Count", f.Built.Type("Int32"), OwnershipKind.Unrestricted, new MemberModifiers()) { DeclaringType = holder });

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        var group = Assert.Single(holder.PackedGroups);
        Assert.Equal([PackedGroupBuilder.StorageName(holder, 0), "Count"], holder.FieldsList.Select(field => field.Name));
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
        var holder = Build(Group("Byte", Field("Boolean", "A")), Group("Int64", Field("Boolean", "B")));

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        Assert.Equal([PackedGroupBuilder.StorageName(holder, 0), PackedGroupBuilder.StorageName(holder, 1)], holder.FieldsList.Select(field => field.Name));
        Assert.Equal(2, holder.FieldsList.Select(field => field.Name).Distinct().Count());
        Assert.Equal(["Byte", "Int64"], holder.PackedGroups.Select(group => group.Storage.Type.Name));
    }

    [Fact]
    public void NoNameInSourceReachesTheStorage()
    {
        var holder = Build(Group("Byte", Field("Boolean", "A")));

        _ = Assert.IsType<NotFoundResult>(TypeMemberLookup.Find(holder, LookupRequest.Member(holder.FieldsList[0].Name, MemberVisibility.InstanceOnly, null)));
        _ = Assert.IsType<PropertyResult>(TypeMemberLookup.Find(holder, LookupRequest.Member("A", MemberVisibility.InstanceOnly, null)));
    }

    [Fact]
    public void AModifierAPackedFieldCannotTakeIsKeptForTheRuleAndLeftOffTheMember()
    {
        var owned = Field("Boolean", "C");
        owned.OwnershipSpecifier = new OwnedSpecifierOwnershipSpecifierNode();
        var lent = Field("Boolean", "D");
        lent.OwnershipSpecifier = new ReadonlyRefSpecifierOwnershipSpecifierNode();
        var holder = Build(Group("Byte",
            Field("Boolean", "A", modifiers: [.. Public(), new StaticModifierModifierNode()]),
            Field("Boolean", "B", modifiers: [new ReadonlyModifierModifierNode()]),
            owned,
            lent));

        var group = Assert.Single(holder.PackedGroups);
        Assert.Equal([["static"], ["readonly"], ["owned"], ["readonly ref"]], group.Entries.Select(entry => entry.Refused));
        Assert.All(holder.PropertiesList, property => Assert.False(property.Modifiers.IsStatic || property.Modifiers.IsReadonly || property.Modifiers.IsOwned));
    }

    [Theory]
    [InlineData("pack", "'pack(...) { ... }' is not a member. A group of fields that share storage is written 'packed(type) { ... }', and a constructor names each of its parameters.")]
    [InlineData("Holder", "'Holder(...) { ... }' is not a member. A group of fields that share storage is written 'packed(type) { ... }', and a constructor names each of its parameters.")]
    public void AnotherWordInPlaceOfPackedIsRefusedAndNothingIsBuilt(string word, string message)
    {
        var holder = Build(Group("Byte", word, 16, Field("Boolean", "A")));

        var diagnostic = Assert.Single(f.Diagnostics.ToImmutableArray());
        Assert.Equal("MIST0730", diagnostic.Number.Value);
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Equal(message, diagnostic.Message);
        Assert.Equal(17, diagnostic.Position().Start.Column);
        Assert.Empty(holder.PackedGroups);
        Assert.Empty(holder.FieldsList);
        Assert.Empty(holder.PropertiesList);
    }

    [Fact]
    public void AnotherWordInPlaceOfReservedIsRefusedAndTheFieldsAroundItAreBuilt()
    {
        var holder = Build(Group("Byte", Field("Boolean", "A"), Gap("gap", "3", 42), Field("Boolean", "B")));

        var diagnostic = Assert.Single(f.Diagnostics.ToImmutableArray());
        Assert.Equal("MIST0731", diagnostic.Number.Value);
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Equal("'gap 3;' is not a packed field. Bits that no field takes are written 'reserved 3;'.", diagnostic.Message);
        Assert.Equal(43, diagnostic.Position().Start.Column);
        Assert.Equal(["A", "B"], holder.PropertiesList.Select(property => property.Name));
        Assert.Equal([0, 0], Assert.Single(holder.PackedGroups).Entries.Select(entry => entry.Reserved));
    }

    [Fact]
    public void AFieldOfATypeNamedReservedIsAPackedField()
    {
        var holder = Build(Group("Byte", Field("reserved", "Int32")));

        Assert.Equal("Int32", Assert.Single(holder.PropertiesList).Name);
        Assert.Contains(f.Diagnostics.ToImmutableArray(), diagnostic => diagnostic.Message.Contains("reserved", StringComparison.Ordinal));
    }

    private StructType Build(params PackedGroupDeclarationNode[] groups)
    {
        var holder = new StructType("Holder", "Probe", f.Types, null, null);
        foreach(var group in groups)
        {
            PackedGroupBuilder.Resolve(group, holder, f.Builder, f.Builder.Resolver);
        }

        return holder;
    }

    private static PackedGroupDeclarationNode Group(string storage, params PackedEntryNode[] entries)
    {
        return Group(storage, PackedGroupBuilder.Word, 16, entries);
    }

    private static PackedGroupDeclarationNode Group(string storage, string word, int offset, params PackedEntryNode[] entries)
    {
        var node = BindingFragments.At<PackedGroupDeclarationNode>(offset);
        node.Word = BindingFragments.Token(word);
        node.Storage = BindingFragments.TypeName(storage);
        node.Entries = [.. entries];
        return node;
    }

    private static PackedFieldPackedEntryNode Field(string type, string name, string? width = null, bool initialized = false, ModifierNode[]? modifiers = null)
    {
        var node = BindingFragments.At<PackedFieldPackedEntryNode>();
        node.Modifiers = [.. modifiers ?? []];
        node.Type = BindingFragments.TypeName(type);
        node.Name = BindingFragments.Token(name);
        node.Width = width is null ? null : new PackedWidthNode { Bits = BindingFragments.Token(width) };
        node.Initializer = initialized ? BindingFragments.Expression(BindingFragments.Identifier("start")) : null;
        return node;
    }

    private static PackedGapPackedEntryNode Gap(string word, string count, int offset = 30)
    {
        var node = BindingFragments.At<PackedGapPackedEntryNode>(offset);
        node.Word = BindingFragments.Token(word);
        node.Count = BindingFragments.Token(count);
        return node;
    }

    private static ModifierNode[] Public()
    {
        return [new PublicModifierModifierNode()];
    }
}