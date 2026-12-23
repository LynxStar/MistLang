using Mist.ProgramAnalysis;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class EnumMemberDemandTests
{
    private readonly ClassType integer = new HandBuiltModel().Type("Int32");
    private readonly EnumType x;
    private readonly EnumType y;

    public EnumMemberDemandTests()
    {
        x = Enum("X");
        y = Enum("Y");
    }

    [Fact]
    public void EnumsThatReadEachOtherAndBothComputeAreAGroup()
    {
        var (p, r) = (Member(x, "P"), Member(x, "R", Call(Five())));
        p.Value = Read(y, Member(y, "Q", Call(Five())));
        _ = Member(y, "S", Read(x, r));

        Assert.Equal(new HashSet<EnumType> { x, y }, EnumMemberDemand.Group(x));
        Assert.Equal(new HashSet<EnumType> { x, y }, EnumMemberDemand.Group(y));
    }

    [Fact]
    public void EnumsThatWritingOutSeparatesAreNoGroup()
    {
        var (p, r) = (Member(x, "P"), Member(x, "R", Five()));
        p.Value = Read(y, Member(y, "Q", Read(x, r)));

        Assert.Empty(EnumMemberDemand.Group(x));
        Assert.Empty(EnumMemberDemand.Group(y));
    }

    [Fact]
    public void AnEnumOnlyReadOneWayIsNoGroup()
    {
        _ = Member(x, "P", Call(Read(y, Member(y, "Q", Call(Five())))));

        Assert.Empty(EnumMemberDemand.Group(x));
        Assert.Empty(EnumMemberDemand.Group(y));
    }

    [Fact]
    public void AnEnumTheGroupReadsButThatReadsNoneOfItIsLeftOut()
    {
        var w = Enum("W");
        var r = Member(x, "R", Five());
        var q = Member(y, "Q", Read(x, r));
        _ = Member(x, "P", Read(y, q));
        _ = Member(x, "U", Read(w, Member(w, "A", Call(Five()))));
        _ = Member(y, "T", Read(w, Member(w, "B", Five())));

        Assert.Equal(new HashSet<EnumType> { x, y }, EnumMemberDemand.Group(y));
        Assert.Empty(EnumMemberDemand.Group(w));
    }

    [Fact]
    public void AnEnumAValueReadsBeforeAnyEffectIsInitializedAheadOfIt()
    {
        var q = Member(y, "Q", Call(Read(x, Member(x, "R", Five()))));

        Assert.Equal([x], EnumMemberDemand.Ahead(q, y, Pair()));
    }

    [Fact]
    public void AnEnumAValueReadsAfterACallIsNotInitializedAheadOfTheCall()
    {
        var q = Member(y, "Q", Call(Call(Five()), Read(x, Member(x, "R", Five()))));

        Assert.Empty(EnumMemberDemand.Ahead(q, y, Pair()));
    }

    [Fact]
    public void AnEnumThatCannotFinishWithoutTheMemberIsInitializedAheadOfEvenACall()
    {
        var q = Member(y, "Q", Call(Call(Five()), Read(x, Member(x, "R", Call(Five())))));
        _ = Member(x, "P", Read(y, q));

        Assert.Equal([x], EnumMemberDemand.Ahead(q, y, Pair()));
    }

    [Fact]
    public void EnumsThatOnlyAKeptVariantHoldsTogetherAreAGroup()
    {
        var r = Member(x, "R", Five());
        _ = Member(x, "P", Call(y, Read(y, Member(y, "Q", Read(x, r)))));
        _ = Member(y, "S", Call(Read(x, r)));

        Assert.Equal(new HashSet<EnumType> { x, y }, EnumMemberDemand.Group(x));
    }

    [Fact]
    public void AMemberTestedByAPatternIsRepeatableAndHoldsTheEnumsTogether()
    {
        var (p, r) = (Member(x, "P"), Member(x, "R", Five()));
        var q = Member(y, "Q", Read(x, r));
        p.Value = Choice(Read(y, q), Five());

        Assert.Equal(new HashSet<EnumType> { x, y }, EnumMemberDemand.Group(x));
        Assert.True(EnumMemberDemand.IsRepeatable(p));
        Assert.True(EnumMemberDemand.IsRepeatable(q));
    }

    [Fact]
    public void AMemberThatCallsOrThatAnArmLeadsBackToIsNotRepeatable()
    {
        var (p, called) = (Member(x, "P"), Member(x, "R", Call(Five())));
        var q = Member(y, "Q", Choice(Five(), Read(x, p)));
        p.Value = Choice(Read(y, q), Five());

        Assert.False(EnumMemberDemand.IsRepeatable(called));
        Assert.False(EnumMemberDemand.IsRepeatable(p));
        Assert.Empty(EnumMemberDemand.Ahead(p, x, Pair()));
    }

    private HashSet<EnumType> Pair()
    {
        return [x, y];
    }

    private SwitchExpression Choice(Expression scrutinee, Expression result)
    {
        var above = new ComparisonPattern(HandBuiltModel.Node(), scrutinee.Type, ComparisonKind.GreaterThan, HandBuiltModel.Literal(integer, 3));
        return new SwitchExpression(HandBuiltModel.Node(), scrutinee, [new SwitchArm(HandBuiltModel.Node(), above, null, result)], integer);
    }

    private static MemberAccessExpression Read(EnumType type, EnumMember member)
    {
        return new MemberAccessExpression(
            HandBuiltModel.Node(), new TypeReferenceExpression(HandBuiltModel.Node(), type), member.Name, type, member: new EnumMemberResult(member, type));
    }

    private InvocationExpression Call(params Expression[] arguments)
    {
        return Call(integer, arguments);
    }

    private InvocationExpression Call(IMistType parameter, params Expression[] arguments)
    {
        return new InvocationExpression(
            HandBuiltModel.Node(), new TypeReferenceExpression(HandBuiltModel.Node(), integer), arguments, integer, method: null, [.. arguments.Select(_ => parameter)]);
    }

    private static EnumMember Member(EnumType type, string name, Expression? value = null)
    {
        var member = new EnumMember(name, false, value);
        type.MembersList.Add(member);
        return member;
    }

    private EnumType Enum(string name)
    {
        return new EnumType(name, "Probe", null, null, null) { Assembly = new MistAssembly("Probe", MistAssemblyKind.Self), UnderlyingType = integer };
    }

    private LiteralExpression Five()
    {
        return HandBuiltModel.Literal(integer, 5);
    }
}