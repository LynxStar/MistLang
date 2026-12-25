using Mist.ProgramAnalysis;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class EnumMemberOrderTests
{
    private readonly ClassType integer = new HandBuiltModel().Type("Int32");
    private readonly EnumType type;

    public EnumMemberOrderTests()
    {
        type = HandBuiltModel.Enum("Fwd", integer);
    }

    [Fact]
    public void AMemberFollowsTheLaterMembersItsValueNames()
    {
        var (a, b, c) = (Member("A"), Member("B"), Member("C"));
        a.Value = Sum(Read(c), Read(b));
        b.Value = Read(c);
        c.Value = Three();

        Assert.Equal([c, b, a], EnumMemberOrder.Of(type, new HashSet<MemberAccessExpression>()));
        Assert.Null(EnumMemberOrder.Circular(type));
    }

    [Fact]
    public void MembersNamingOnlyEarlierOnesKeepTheirDeclaredOrder()
    {
        var (a, b, c) = (Member("A"), Member("B"), Member("C"));
        a.Value = Three();
        b.Value = Three();
        c.Value = Read(a);

        Assert.Equal([a, b, c], EnumMemberOrder.Of(type, new HashSet<MemberAccessExpression>()));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AMemberReachedFromItsOwnValueIsCircular(bool throughAnotherEnum)
    {
        var (a, b) = (Member("A"), Member("B"));
        a.Value = Read(b);
        b.Value = Sum(Three(), Read(a));

        if(throughAnotherEnum)
        {
            var other = new EnumMember("Other", false, Read(a));
            a.Value = Read(other, HandBuiltModel.Enum("Elsewhere", integer));
            b.Value = Three();
        }

        Assert.Same(a, EnumMemberOrder.Circular(type));
    }

    [Fact]
    public void ALoopThatADeferredOperandClosesIsLeftAsDeclared()
    {
        var (a, b) = (Member("A"), Member("B"));
        a.Value = new CoalesceExpression(HandBuiltModel.Node(), Three(), Read(b), integer);
        b.Value = Read(a);

        Assert.Null(EnumMemberOrder.Circular(type));
        Assert.Equal([a, b], EnumMemberOrder.Of(type, new HashSet<MemberAccessExpression>()));
    }

    [Fact]
    public void AWrittenOutReadMovesNothingThatAlreadyPrecedesItsMember()
    {
        var (c, a, b) = (Member("C"), Member("A"), Member("B"));
        a.Value = Three();
        b.Value = Three();
        var written = Read(new EnumMember("Q", false, Read(b)), HandBuiltModel.Enum("Other", integer));
        c.Value = Sum(written, Sum(Read(a), Read(b)));

        Assert.Equal([a, b, c], EnumMemberOrder.Of(type, new HashSet<MemberAccessExpression> { written }));
    }

    private EnumMember Member(string name)
    {
        var member = new EnumMember(name, false, null);
        type.MembersList.Add(member);
        return member;
    }

    private MemberAccessExpression Read(EnumMember member, EnumType? declaring = null)
    {
        IMistType owner = declaring ?? type;
        return new MemberAccessExpression(
            HandBuiltModel.Node(), new TypeReferenceExpression(HandBuiltModel.Node(), owner), member.Name, owner, member: new EnumMemberResult(member, owner));
    }

    private BinaryExpression Sum(Expression left, Expression right)
    {
        return new BinaryExpression(HandBuiltModel.Node(), left, BinaryOperatorKind.Add, right, integer);
    }

    private LiteralExpression Three()
    {
        return HandBuiltModel.Literal(integer, 3);
    }
}