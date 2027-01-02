using System.Numerics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class PackedEnumBindingTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(16)]
    [InlineData(32)]
    [InlineData(63)]
    [InlineData(64)]
    [InlineData(65)]
    [InlineData(1051)]
    public void PlainMembersCountBitsRatherThanNumbers(int count)
    {
        var members = Enumerable.Range(0, count).Select(index => $"F{index}");
        var type = Bind(Declaration(string.Join(", ", members)));

        Assert.Equal(count, type.FlagWidth);
        Assert.Equal((BigInteger.One << count) - 1, type.OwnedFlags);
        Assert.Equal(BigInteger.One << (count - 1), type.MembersList[^1].FlagBits);
        Assert.Equal(count <= 8 ? "Byte" : count <= 16 ? "UInt16" : count <= 32 ? "UInt32" : "UInt64", type.UnderlyingType!.Name);
    }

    [Fact]
    public void DefaultAndSkippedBitsDoNotDeclareFlags()
    {
        var type = Bind(Declaration("default None, Read, _: 64, Write"));

        Assert.Equal(3, type.MembersList.Count);
        Assert.Equal(BigInteger.Zero, type.MembersList[0].FlagBits);
        Assert.Equal(BigInteger.One, type.MembersList[1].FlagBits);
        Assert.Equal(BigInteger.One << 65, type.MembersList[2].FlagBits);
        Assert.Equal(new BigInteger(66), type.FlagWidth);
        Assert.Equal(((BigInteger.One << 64) - 1) << 1, type.SkippedFlags);
    }

    [Fact]
    public void ASkipPastWhatTheCompilerCountsIsRetainedForASourceDiagnostic()
    {
        var declaration = ParsedSyntax.Parse(
            "enum Access { A, _: 18446744073709551616, B, _, default None, C = (1 << 200000000) }",
            MistParser.WithPositions.ParseEnumDeclaration);
        var skip = declaration.Members!.EnumMembers[0];
        var type = Bind(declaration);
        Assert.Same(skip, type.FlagLimitError);
        Assert.Equal(PackedEnumBinder.MostFlags, type.FlagWidth);
        Assert.Null(type.MembersList[1].Value);
        Assert.Equal(BigInteger.Zero, type.MembersList[2].FlagBits);
        Assert.Equal(BigInteger.Zero, type.SkippedFlags);
    }

    [Fact]
    public void AGenericFlagMemberRetainsItsReceiversTypeArguments()
    {
        var f = new BindingFragments();
        var type = new EnumType("Access<>", "Probe", f.Types, null, null)
        {
            IsFlags = true,
            Assembly = new MistAssembly("Probe", MistAssemblyKind.Self),
            UnderlyingType = f.Built.Type("Byte"),
        };
        type.TypeParametersList.Add(new TypeParameter("T", 0, type.Scope, type));
        type.MembersList.Add(new EnumMember("Read", false, HandBuiltModel.Literal(type.UnderlyingType, 1)));
        f.Register(type);
        var access = (GenericTypeMemberAccessExpressionPrimaryNode)ParsedSyntax.Postfix("Access<Int32>.Read").Target;

        var bound = Assert.IsType<MemberAccessExpression>(GenericTypeMemberBinder.BindMemberAccess(access, f.Binding, f.Builder));
        var closed = Assert.IsType<ConstructedType>(bound.Type);
        Assert.Same(type, closed.Definition);
        Assert.Same(f.Built.Type("Int32"), Assert.Single(closed.TypeArguments));
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void AShiftPastWhatTheCompilerCountsIsRetainedForASourceDiagnostic()
    {
        var declaration = Declaration("A, B = (1 << 200000000)");
        var beyond = declaration.Members!.EnumMembers[0];
        var type = Bind(declaration);
        Assert.Same(beyond, type.FlagLimitError);
    }

    public static TheoryData<string, string, int[]> MaskedNumbers()
    {
        return new TheoryData<string, string, int[]>
        {
            { "2 & ~A, 4", "A, B = (2 & ~A), C = 4", [1, 2, 4] },
            { "2 & ~A, next", "A, B = (2 & ~A), C", [1, 2, 4] },
            { "~A & 2, next", "A, B = (~A & 2), C", [1, 2, 4] },
            { "6 & ~4, next", "A, B = (6 & ~4), C", [1, 2, 4] },
            { "~~2, next", "A, B = ~~2, C", [1, 2, 4] },
            { "(A << 1) & ~A", "A, B = ((A << 1) & ~A), C = 4", [1, 2, 4] },
            { "(~0 << 1) & 2", "A, B = ((~0 << 1) & 2), C", [1, 2, 4] },
            { "1 << (2 & ~A)", "A, B, C = (1 << (2 & ~A))", [1, 2, 4] },
            { "a count naming a later flag", "A, C = (1 << (2 & ~A)), B = 2", [1, 4, 2] },
            { "~A before its flags", "A, NotA = ~A, B, C = (4 & ~A)", [1, 6, 2, 4] },
            { "~4 owns nothing", "A, Rest = ~4, B", [1, 3, 2] },
            { "complements do not own each other", "A, X = ~1, Y = ~4", [1, 0, 1] },
            { "2 & 0 owns nothing", "A, None = (2 & 0), All = ~0, B", [1, 0, 3, 2] },
        };
    }

    [Theory]
    [MemberData(nameof(MaskedNumbers))]
    public void ANumberMaskedWithAComplementOwnsItsBits(string shape, string members, int[] expected)
    {
        var type = Bind(Declaration(members));

        Assert.True(expected.Select(bits => (BigInteger?)bits).SequenceEqual(type.MembersList.Select(member => member.FlagBits)), shape);
        Assert.Equal(expected.Aggregate(0, (all, bits) => all | bits), type.OwnedFlags);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AComplementedShiftCountSetsTheFinalCursorAndWidth(bool following)
    {
        var members = following ? "A, B = (1 << (2 & ~A)), C, D = 2" : "A, B = (1 << (2 & ~A)), D = 2";
        var type = Bind(Declaration(members));

        Assert.Equal(following ? 4 : 3, type.FlagWidth);
        Assert.Equal(following ? 15 : 7, type.OwnedFlags);
        Assert.Equal(following ? [1, 4, 8, 2] : new[] { 1, 4, 2 }, type.MembersList.Select(member => (int)member.FlagBits!.Value));
    }

    [Fact]
    public void ReconciliationMovesSkipsAndValuesThatReferenceTheShiftedMember()
    {
        var type = Bind(Declaration("A, B = (1 << (2 & ~A)), C = (1 << B), _: 2, E, D = 2"));

        Assert.Equal(new[] { 1, 4, 16, 128, 2 }, type.MembersList.Select(member => (int)member.FlagBits!.Value));
        Assert.Equal(8, type.FlagWidth);
        Assert.Equal(151, type.OwnedFlags);
        Assert.Equal(96, type.SkippedFlags);
    }

    [Fact]
    public void InferredWidthIncludesFlagsShiftedFromAnEarlierMember()
    {
        var type = Bind(Declaration("A, B = (A << 8)"));

        Assert.Equal(9, type.FlagWidth);
        Assert.Equal(new[] { 1, 256 }, type.MembersList.Select(member => (int)member.FlagBits!.Value));
    }

    [Fact]
    public void CircularAllocationRetainsTheMemberWhoseShiftCountChanges()
    {
        var declaration = ParsedSyntax.Parse(
            "enum Access { A, B = (1 << (2 & ~A)), Also = B, C }",
            MistParser.WithPositions.ParseEnumDeclaration);
        var shifted = declaration.Members!.EnumMembers[0];
        var type = Bind(declaration);

        Assert.Same(shifted, type.FlagAllocationError);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AValueThatChangesItsOwnComplementTurnsOnAFlagTheEnumDoesNotOwn(bool shifts)
    {
        var type = Bind(Declaration(shifts ? "A, B = (~0 << 1)" : "A, B = (2 ^ ~A)"));

        Assert.Equal(new BigInteger(2), type.MembersList[1].FlagBits);
        Assert.Equal(BigInteger.One, type.OwnedFlags);
    }

    [Fact]
    public void ACloneReadsQualifiedSourceNamesAndLeavesInvalidReferencesUnbound()
    {
        var declaration = ParsedSyntax.Parse(
            "enum Source { A, Bad = Later, Both = (Source.A | A), _: 71, Later, Rest = ~Both }",
            MistParser.WithPositions.ParseEnumDeclaration);
        var source = new EnumType("Source", "Probe", null, null, declaration);
        var type = BindWithStorage(declaration, source, 12, null);

        Assert.Null(type.MembersList[1].Value);
        Assert.Null(type.MembersList[1].FlagBits);
        Assert.Equal(BigInteger.One, type.MembersList[2].FlagBits);
        Assert.Equal(BigInteger.One << 72, type.MembersList[4].FlagBits);
        Assert.Equal((BigInteger.One << 72) | 1, type.OwnedFlags);
        Assert.Equal(96, type.FlagWidth);
        _ = Assert.IsType<BigInteger>(Assert.IsType<LiteralExpression>(type.MembersList[0].Value).Value);
    }

    [Fact]
    public void SignedBackingKeepsRawFlagsAndBoxesOnlyFittingValues()
    {
        var declaration = ParsedSyntax.Parse("enum Access { High = 128, Beyond = 256 }", MistParser.WithPositions.ParseEnumDeclaration);
        var type = BindWithStorage(declaration, null, 3, "SByte");

        Assert.Equal(8, type.FlagWidth);
        Assert.Equal(new BigInteger(128), type.MembersList[0].FlagBits);
        Assert.Equal(sbyte.MinValue, Assert.IsType<LiteralExpression>(type.MembersList[0].Value).Value);
        Assert.Equal(new BigInteger(256), Assert.IsType<LiteralExpression>(type.MembersList[1].Value).Value);
    }

    private static EnumType Bind(EnumDeclarationNode declaration)
    {
        return BindWithStorage(declaration, null, null, null);
    }

    private static EnumType BindWithStorage(EnumDeclarationNode declaration, EnumType? source, int? length, string? backing)
    {
        var fragments = new BindingFragments();
        var type = new EnumType("Access", "Probe", null, null, declaration)
        {
            IsFlags = true,
            PackedSource = source,
            HasFlagBacking = backing is not null,
            UnderlyingType = backing is null ? null : fragments.Built.Type(backing),
            Packing = new PackedRegion(BindingFragments.At<PackedSpecifierNode>(), true, length, null),
        };
        foreach(var member in new[] { declaration.Members!.EnumMember }.Concat(declaration.Members.EnumMembers).Where(member => member.Name.Lexeme != "_"))
        {
            type.MembersList.Add(new EnumMember(member.Name.Lexeme, member.IsDefault is not null, null, member));
        }

        foreach(var primitive in new[] { "UInt16", "UInt32", "UInt64" })
        {
            _ = fragments.Built.Model.RegisterType(fragments.Built.Type(primitive));
        }

        EnumMemberBinder.BindAll(type, fragments.Builder);
        return type;
    }

    private static EnumDeclarationNode Declaration(string members)
    {
        return ParsedSyntax.Parse($"enum Access {{ {members} }}", MistParser.WithPositions.ParseEnumDeclaration);
    }
}