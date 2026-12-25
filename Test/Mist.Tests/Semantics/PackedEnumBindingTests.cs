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
using static Mist.Tests.Helpers.BitwiseSyntax;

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
        var members = Enumerable.Range(0, count).Select(index => Member($"F{index}")).ToArray();
        var type = Bind(members);

        Assert.Equal(count, type.FlagWidth);
        Assert.Equal((BigInteger.One << count) - 1, type.OwnedFlags);
        Assert.Equal(BigInteger.One << (count - 1), type.MembersList[^1].FlagBits);
        Assert.Equal(count <= 8 ? "Byte" : count <= 16 ? "UInt16" : count <= 32 ? "UInt32" : "UInt64", type.UnderlyingType!.Name);
    }

    [Fact]
    public void DefaultAndSkippedBitsDoNotDeclareFlags()
    {
        var none = Member("None");
        none.IsDefault = BindingFragments.Token("default");
        var skipped = Member("_");
        skipped.Count = BindingFragments.Expression(new IntegerLiteralExpressionPrimaryNode { IntegerLiteral = BindingFragments.Token("64") });

        var type = Bind(none, Member("Read"), skipped, Member("Write"));

        Assert.Equal(3, type.MembersList.Count);
        Assert.Equal(BigInteger.Zero, type.MembersList[0].FlagBits);
        Assert.Equal(BigInteger.One, type.MembersList[1].FlagBits);
        Assert.Equal(BigInteger.One << 65, type.MembersList[2].FlagBits);
        Assert.Equal(new BigInteger(66), type.FlagWidth);
        Assert.Equal(((BigInteger.One << 64) - 1) << 1, type.SkippedFlags);
    }

    [Fact]
    public void AnUnrepresentableSkipIsRetainedForASourceDiagnostic()
    {
        var limit = new FlagLimit(1000, "the target's reason");
        var skip = Member("_");
        skip.Count = BindingFragments.Expression(new IntegerLiteralExpressionPrimaryNode { IntegerLiteral = BindingFragments.Token("2000000000") });
        var type = Bind(limit, Member("A"), skip, Member("B"));
        Assert.Same(skip, type.FlagLimitError);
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
        var access = BindingFragments.At<GenericTypeMemberAccessExpressionPrimaryNode>();
        access.Type = BindingFragments.Name("Access");
        access.TypeArgs = BindingFragments.TypeArguments("Int32");
        access.Member = BindingFragments.Token("Read");

        var bound = Assert.IsType<MemberAccessExpression>(GenericTypeMemberBinder.BindMemberAccess(access, f.Binding, f.Builder));
        var closed = Assert.IsType<ConstructedType>(bound.Type);
        Assert.Same(type, closed.Definition);
        Assert.Same(f.Built.Type("Int32"), Assert.Single(closed.TypeArguments));
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void AShiftPastTheTargetsLimitIsRetainedForASourceDiagnostic()
    {
        var beyond = Member("B", Shifted(Number(1), Number(1000)));
        var type = Bind(new FlagLimit(1000, "the target's reason"), Member("A"), beyond);
        Assert.Same(beyond, type.FlagLimitError);
    }

    public static TheoryData<string, EnumMemberNode[], int[]> MaskedNumbers()
    {
        return new TheoryData<string, EnumMemberNode[], int[]>
        {
            { "2 & ~A, 4", [Member("A"), Member("B", And(Number(2), Not(Name("A")))), Member("C", Number(4))], [1, 2, 4] },
            { "2 & ~A, next", [Member("A"), Member("B", And(Number(2), Not(Name("A")))), Member("C")], [1, 2, 4] },
            { "~A & 2, next", [Member("A"), Member("B", And(Not(Name("A")), Number(2))), Member("C")], [1, 2, 4] },
            { "6 & ~4, next", [Member("A"), Member("B", And(Number(6), Not(Number(4)))), Member("C")], [1, 2, 4] },
            { "~~2, next", [Member("A"), Member("B", Not(Not(Number(2)))), Member("C")], [1, 2, 4] },
            { "(A << 1) & ~A", [Member("A"), Member("B", And(Shifted(Name("A"), Number(1)), Not(Name("A")))), Member("C", Number(4))], [1, 2, 4] },
            { "(~0 << 1) & 2", [Member("A"), Member("B", And(Shifted(Not(Number(0)), Number(1)), Number(2))), Member("C")], [1, 2, 4] },
            { "1 << (2 & ~A)", [Member("A"), Member("B"), Member("C", Shifted(Number(1), And(Number(2), Not(Name("A")))))], [1, 2, 4] },
            { "a count naming a later flag", [Member("A"), Member("C", Shifted(Number(1), And(Number(2), Not(Name("A"))))), Member("B", Number(2))], [1, 4, 2] },
            { "~A before its flags", [Member("A"), Member("NotA", Not(Name("A"))), Member("B"), Member("C", And(Number(4), Not(Name("A"))))], [1, 6, 2, 4] },
            { "~4 owns nothing", [Member("A"), Member("Rest", Not(Number(4))), Member("B")], [1, 3, 2] },
            { "complements do not own each other", [Member("A"), Member("X", Not(Number(1))), Member("Y", Not(Number(4)))], [1, 0, 1] },
            { "2 & 0 owns nothing", [Member("A"), Member("None", And(Number(2), Number(0))), Member("All", Not(Number(0))), Member("B")], [1, 0, 3, 2] },
        };
    }

    [Theory]
    [MemberData(nameof(MaskedNumbers))]
    public void ANumberMaskedWithAComplementOwnsItsBits(string shape, EnumMemberNode[] members, int[] expected)
    {
        var type = Bind(members);

        Assert.True(expected.Select(bits => (BigInteger?)bits).SequenceEqual(type.MembersList.Select(member => member.FlagBits)), shape);
        Assert.Equal(expected.Aggregate(0, (all, bits) => all | bits), type.OwnedFlags);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AComplementedShiftCountSetsTheFinalCursorAndWidth(bool following)
    {
        var members = new List<EnumMemberNode>
        {
            Member("A"),
            Member("B", Shifted(Number(1), And(Number(2), Not(Name("A"))))),
        };
        if(following)
        {
            members.Add(Member("C"));
        }

        members.Add(Member("D", Number(2)));
        var type = Bind([.. members]);

        Assert.Equal(following ? 4 : 3, type.FlagWidth);
        Assert.Equal(following ? 15 : 7, type.OwnedFlags);
        Assert.Equal(following ? [1, 4, 8, 2] : new[] { 1, 4, 2 }, type.MembersList.Select(member => (int)member.FlagBits!.Value));
    }

    [Fact]
    public void ReconciliationMovesSkipsAndValuesThatReferenceTheShiftedMember()
    {
        var skip = Member("_");
        skip.Count = BindingFragments.Expression(Number(2));
        var type = Bind(Member("A"), Member("B", Shifted(Number(1), And(Number(2), Not(Name("A"))))),
            Member("C", Shifted(Number(1), Name("B"))), skip, Member("E"), Member("D", Number(2)));

        Assert.Equal(new[] { 1, 4, 16, 128, 2 }, type.MembersList.Select(member => (int)member.FlagBits!.Value));
        Assert.Equal(8, type.FlagWidth);
        Assert.Equal(151, type.OwnedFlags);
        Assert.Equal(96, type.SkippedFlags);
    }

    [Fact]
    public void InferredWidthIncludesFlagsShiftedFromAnEarlierMember()
    {
        var type = Bind(Member("A"), Member("B", Shifted(Name("A"), Number(8))));

        Assert.Equal(9, type.FlagWidth);
        Assert.Equal(new[] { 1, 256 }, type.MembersList.Select(member => (int)member.FlagBits!.Value));
    }

    [Fact]
    public void CircularAllocationRetainsTheMemberWhoseShiftCountChanges()
    {
        var shifted = Member("B", Shifted(Number(1), And(Number(2), Not(Name("A")))));
        var type = Bind(Member("A"), shifted, Member("C"));

        Assert.Same(shifted, type.FlagAllocationError);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AValueThatChangesItsOwnComplementTurnsOnAFlagTheEnumDoesNotOwn(bool shifts)
    {
        var type = Bind(Member("A"), Member("B", shifts ? Shifted(Not(Number(0)), Number(1)) : Xor(Number(2), Not(Name("A")))));

        Assert.Equal(new BigInteger(2), type.MembersList[1].FlagBits);
        Assert.Equal(BigInteger.One, type.OwnedFlags);
    }

    private static EnumType Bind(params EnumMemberNode[] members)
    {
        return Bind(FlagLimit.Compiler, members);
    }

    private static EnumType Bind(FlagLimit limit, params EnumMemberNode[] members)
    {
        var declaration = BindingFragments.At<EnumDeclarationNode>();
        declaration.Members = new EnumMemberListNode { EnumMember = members[0], EnumMembers = [.. members.Skip(1)] };
        var type = new EnumType("Access", "Probe", null, null, declaration)
        {
            IsFlags = true,
            FlagLimit = limit,
            Packing = new PackedRegion(BindingFragments.At<PackedSpecifierNode>(), true, null, null),
        };
        foreach(var member in members.Where(member => member.Name.Lexeme != "_"))
        {
            type.MembersList.Add(new EnumMember(member.Name.Lexeme, member.IsDefault is not null, null, member));
        }

        var fragments = new BindingFragments();
        foreach(var primitive in new[] { "UInt16", "UInt32", "UInt64" })
        {
            _ = fragments.Built.Model.RegisterType(fragments.Built.Type(primitive));
        }

        PackedEnumBinder.Bind(type, fragments.Builder);
        return type;
    }

    private static EnumMemberNode Member(string name, UnaryNode? value = null)
    {
        var member = BindingFragments.At<EnumMemberNode>();
        member.Name = BindingFragments.Token(name);
        member.Value = value is null ? null : BindingFragments.Expression(value);
        return member;
    }
}