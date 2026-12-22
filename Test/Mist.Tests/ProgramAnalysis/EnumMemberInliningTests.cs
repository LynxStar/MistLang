using Mist.ProgramAnalysis;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class EnumMemberInliningTests
{
    private readonly ClassType integer = new HandBuiltModel().Type("Int32");
    private readonly EnumType x;
    private readonly EnumType y;

    public EnumMemberInliningTests()
    {
        x = HandBuiltModel.Enum("X", integer);
        y = HandBuiltModel.Enum("Y", integer);
    }

    [Fact]
    public void AReadOfAnEnumThatReadsThisOneIsWrittenOutAndOrdersTheMemberAfterWhatItReaches()
    {
        var (p, r) = (Member(x, "P"), Member(x, "R", Five()));
        var q = Member(y, "Q", Read(x, r));
        var read = Read(y, q);
        p.Value = read;

        var inlined = EnumMemberInlining.Of(x);

        Assert.Equal([read], inlined);
        Assert.Equal([r, p], EnumMemberOrder.Of(x, inlined));
        Assert.Equal([(MemberAccessExpression)q.Value!], EnumMemberInlining.Of(y));
    }

    [Fact]
    public void EveryReadAlongAChainOfEnumsIsWrittenOutUntilThisEnumIsReached()
    {
        var z = HandBuiltModel.Enum("Z", integer);
        var (p, r) = (Member(x, "P"), Member(x, "R", Five()));
        var last = Member(z, "S", Read(x, r));
        var toLast = Read(z, last);
        var toFirst = Read(y, Member(y, "Q", toLast));
        p.Value = Negated(new CastExpression(HandBuiltModel.Node(), toFirst, integer, [], integer));

        Assert.Equal(new HashSet<MemberAccessExpression> { toFirst, toLast }, EnumMemberInlining.Of(x));
    }

    [Fact]
    public void AReadOfAnEnumThatDoesNotLeadBackStaysARead()
    {
        _ = Member(x, "P", Read(y, Member(y, "Q", Five())));

        Assert.Empty(EnumMemberInlining.Of(x));
    }

    [Fact]
    public void AReadOfAnEnumWhoseInitializerComputesStaysAReadWhileTheOtherSideIsWrittenOut()
    {
        var r = Member(x, "R", Five());
        _ = Member(x, "P", Read(y, Member(y, "Q", Read(x, r))));
        _ = Member(y, "Computed", new CoalesceExpression(HandBuiltModel.Node(), Five(), Five(), integer));

        Assert.Empty(EnumMemberInlining.Of(x));
        _ = Assert.Single(EnumMemberInlining.Of(y));
    }

    [Fact]
    public void AReadThatKeepsTheVariantItselfStaysARead()
    {
        x.UnderlyingType = y;
        var r = Member(x, "R", Read(y, Member(y, "S", Five())));
        _ = Member(x, "P", Read(y, Member(y, "Q", new CastExpression(HandBuiltModel.Node(), Read(x, r), integer, [], integer))));

        Assert.Empty(EnumMemberInlining.Of(x));
    }

    private static EnumMember Member(EnumType type, string name, Expression? value = null)
    {
        var member = new EnumMember(name, false, value);
        type.MembersList.Add(member);
        return member;
    }

    private static MemberAccessExpression Read(EnumType type, EnumMember member)
    {
        return new MemberAccessExpression(
            HandBuiltModel.Node(), new TypeReferenceExpression(HandBuiltModel.Node(), type), member.Name, type, member: new EnumMemberResult(member, type));
    }

    private UnaryExpression Negated(Expression operand)
    {
        return new UnaryExpression(HandBuiltModel.Node(), UnaryOperatorKind.Negate, operand, integer);
    }

    private LiteralExpression Five()
    {
        return HandBuiltModel.Literal(integer, 5);
    }
}