using System.Numerics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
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
        var skip = Member("_");
        skip.Count = BindingFragments.Expression(new IntegerLiteralExpressionPrimaryNode { IntegerLiteral = BindingFragments.Token("2000000000") });
        var type = Bind(Member("A"), skip, Member("B"));
        Assert.Same(skip, type.FlagCapacityError);
    }

    private static EnumType Bind(params EnumMemberNode[] members)
    {
        var declaration = BindingFragments.At<EnumDeclarationNode>();
        declaration.Members = new EnumMemberListNode { EnumMember = members[0], EnumMembers = [.. members.Skip(1)] };
        var type = new EnumType("Access", "Probe", null, null, declaration)
        {
            IsFlags = true,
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

    private static EnumMemberNode Member(string name)
    {
        var member = BindingFragments.At<EnumMemberNode>();
        member.Name = BindingFragments.Token(name);
        return member;
    }
}