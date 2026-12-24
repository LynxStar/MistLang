using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.Parsing;
using Mist.Tests.Helpers;

namespace Mist.Tests.Parsing;

[Trait("Tier", "2")]
public sealed class PackedGroupParsingTests
{
    [Fact]
    public void AGroupIsAMemberWithItsStorageAndItsEntriesInOrder()
    {
        var body = PackedGroupSyntax.Struct("struct S { packed(ushort) { public bool Ready; reserved 3; Mode State : 2 = Mode.Active; int Delta = -1; } int after; }").TypeBody;

        var group = Assert.IsType<PackedGroupMemberMemberDeclarationNode>(body.Members[0]).PackedGroup;
        _ = Assert.IsType<FieldMemberMemberDeclarationNode>(body.Members[1]);
        Assert.Equal("packed", group.Word.Lexeme);
        Assert.Equal(4, group.Entries.Length);

        var ready = Assert.IsType<PackedFieldPackedEntryNode>(group.Entries[0]);
        Assert.Equal("Ready", ready.Name.Lexeme);
        _ = Assert.IsType<PublicModifierModifierNode>(Assert.Single(ready.Modifiers));
        Assert.Null(ready.Width);
        Assert.Null(ready.Initializer);

        var gap = Assert.IsType<PackedGapPackedEntryNode>(group.Entries[1]);
        Assert.Equal("reserved", gap.Word.Lexeme);
        Assert.Equal("3", gap.Count.Lexeme);

        var state = Assert.IsType<PackedFieldPackedEntryNode>(group.Entries[2]);
        Assert.Equal("State", state.Name.Lexeme);
        Assert.Equal("2", state.Width!.Bits.Lexeme);
        Assert.NotNull(state.Initializer);

        var delta = Assert.IsType<PackedFieldPackedEntryNode>(group.Entries[3]);
        Assert.Null(delta.Width);
        Assert.NotNull(delta.Initializer);
    }

    [Theory]
    [InlineData("struct S { packed(ushort) { } }")]
    [InlineData("struct S { packed(ushort) { public bool Ready; reserved 3; private Mode State : 2 = Mode.Active; int Delta = -1; } }")]
    [InlineData("struct S { packed(byte) { bool A; } packed(long) { static readonly bool B; owned int C : 40; } int after; }")]
    [InlineData("struct S { pack(byte) { gap 2; } }")]
    public void TheFormPrintsAndWhatIsPrintedParsesToTheSameText(string source)
    {
        var printed = MistPrettyPrinter.Print(PackedGroupSyntax.Parse(source));

        Assert.Equal(printed, MistPrettyPrinter.Print(PackedGroupSyntax.Parse(printed)));
        Assert.Equal(Squeeze(source), Squeeze(printed));
    }

    [Theory]
    [InlineData("struct packed { packed(int x) { } int reserved; }", typeof(ConstructorMemberMemberDeclarationNode), typeof(FieldMemberMemberDeclarationNode))]
    [InlineData("struct S { int packed; reserved packed2; }", typeof(FieldMemberMemberDeclarationNode), typeof(FieldMemberMemberDeclarationNode))]
    [InlineData("struct S { int packed(int reserved) { return reserved; } packed reserved() { return packed(3); } }", typeof(MethodMemberMemberDeclarationNode), typeof(MethodMemberMemberDeclarationNode))]
    [InlineData("struct S { int packed { get; set; } void M() { int packed = 3; int reserved = packed; packed(reserved); } }", typeof(PropertyMemberMemberDeclarationNode), typeof(MethodMemberMemberDeclarationNode))]
    public void PackedAndReservedStayOrdinaryNames(string source, Type first, Type second)
    {
        var members = PackedGroupSyntax.Struct(source).TypeBody.Members;

        Assert.Equal([first, second], members.Select(member => member.GetType()));
    }

    [Fact]
    public void ReservedBeforeANameIsAFieldOfATypeNamedReserved()
    {
        var body = PackedGroupSyntax.Struct("struct S { packed(byte) { reserved Count; reserved 2; } }").TypeBody;

        var group = Assert.IsType<PackedGroupMemberMemberDeclarationNode>(body.Members[0]).PackedGroup;

        Assert.Equal("Count", Assert.IsType<PackedFieldPackedEntryNode>(group.Entries[0]).Name.Lexeme);
        Assert.Equal("2", Assert.IsType<PackedGapPackedEntryNode>(group.Entries[1]).Count.Lexeme);
    }

    [Theory]
    [InlineData("struct S { packed(ushort) { bool A : ; } }")]
    [InlineData("struct S { packed(ushort) { reserved; } }")]
    [InlineData("struct S { packed(ushort) { bool A } }")]
    [InlineData("struct S { packed(ushort) { void M() { } } }")]
    public void AMalformedGroupIsASyntaxError(string source)
    {
        var bag = new DiagnosticBag();
        var tokens = new Mist.Lexing.MistLexer().Lex(new Mist.Common.Source.SourceText("test.mist", source), bag);

        var result = new Mist.Parsing.MistParser().Parse(tokens, bag);

        Assert.Contains(result.Diagnostics.Concat(bag.ToImmutableArray()), diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
    }

    private static string Squeeze(string text)
    {
        return string.Concat(text.Where(character => !char.IsWhiteSpace(character)));
    }
}