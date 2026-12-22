using Mist.ProgramAnalysis;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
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

    [Fact]
    public void AReadPassedToAValueParameterIsWrittenOut()
    {
        var r = Member(x, "R", Five());
        var read = Read(y, Member(y, "Q", Read(x, r)));
        _ = Member(x, "P", Call(integer, read));

        Assert.Equal([read], EnumMemberInlining.Of(x));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AReadPassedToAParameterThatKeepsTheVariantStaysARead(bool asItsOwnEnum)
    {
        var r = Member(x, "R", Five());
        var read = Read(y, Member(y, "Q", Read(x, r)));
        _ = Member(x, "P", Call(asItsOwnEnum ? y : new ClassType("Object", "System", null, null, null), read));

        Assert.Empty(EnumMemberInlining.Of(x));
    }

    [Fact]
    public void AnEnumOutsideTheLoopThatComputesKeepsNoReadThatNeedsALaterMember()
    {
        var read = AReadBesideAnEnumThatComputes(out var p, out var r);
        x.MembersList.AddRange([p, r]);

        Assert.Equal([read], EnumMemberInlining.Of(x));
    }

    [Fact]
    public void AnEnumOutsideTheLoopThatComputesKeepsAReadThatNeedsAnEarlierMember()
    {
        _ = AReadBesideAnEnumThatComputes(out var p, out var r);
        x.MembersList.AddRange([r, p]);

        Assert.Empty(EnumMemberInlining.Of(x));
    }

    [Fact]
    public void AReadThatMayNotRunStaysAReadWhereWritingItOutWouldReorderACall()
    {
        var (p, r) = (Member(x, "P"), Member(x, "R", Call(integer, Five())));
        var read = Read(y, Member(y, "Q", Read(x, r)));
        p.Value = new CoalesceExpression(HandBuiltModel.Node(), Call(integer, Five()), read, integer);

        Assert.Empty(EnumMemberInlining.Of(x));

        r.Value = Five();
        p.Value = new CoalesceExpression(HandBuiltModel.Node(), Five(), read, integer);

        Assert.Equal([read], EnumMemberInlining.Of(x));
    }

    [Theory]
    [InlineData(nameof(BinaryOperatorKind.Add), true)]
    [InlineData(nameof(BinaryOperatorKind.LessThan), false)]
    public void AnOperandReadForItsValueIsWrittenOut(string kind, bool hasOperator)
    {
        var r = Member(x, "R", Five());
        var read = Read(y, Member(y, "Q", Operation(BinaryOperatorKind.Add, Read(x, r), integer)));
        _ = Member(x, "P", Operation(Enum.Parse<BinaryOperatorKind>(kind), read, hasOperator ? integer : null));

        Assert.Equal([read], EnumMemberInlining.Of(x));
    }

    [Theory]
    [InlineData(nameof(BinaryOperatorKind.Add))]
    [InlineData(nameof(BinaryOperatorKind.Equal))]
    public void AnOperandThatIsFormattedOrComparedAsAVariantStaysARead(string kind)
    {
        var r = Member(x, "R", Five());
        var read = Read(y, Member(y, "Q", Read(x, r)));
        _ = Member(x, "P", Operation(Enum.Parse<BinaryOperatorKind>(kind), read, parameter: null));

        Assert.Empty(EnumMemberInlining.Of(x));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ATupleElementIsWrittenOutOnlyWhereItsSlotTakesTheValue(bool takesTheValue)
    {
        var r = Member(x, "R", Five());
        var read = Read(y, Member(y, "Q", Read(x, r)));
        IMistType slot = takesTheValue ? integer : y;
        var tuple = new TupleLiteralExpression(HandBuiltModel.Node(), [read, Five()], [null, null], integer) { ContextualSlots = [slot, integer] };
        _ = Member(x, "P", Call(integer, tuple));

        Assert.Equal(takesTheValue ? [read] : [], EnumMemberInlining.Of(x));
    }

    private MemberAccessExpression AReadBesideAnEnumThatComputes(out EnumMember p, out EnumMember r)
    {
        var w = HandBuiltModel.Enum("W", integer);
        var computed = Member(w, "A", Call(integer, Five()));
        r = new EnumMember("R", false, Five());
        var read = Read(y, Member(y, "Q", Read(x, r)));
        p = new EnumMember("P", false, read);
        _ = Member(y, "T", Read(w, computed));
        return read;
    }

    private BinaryExpression Operation(BinaryOperatorKind kind, MemberAccessExpression left, IMistType? parameter)
    {
        var selected = parameter is null
            ? null
            : new Operator(OperatorKind.Plus, parameter, [new Parameter("a", parameter), new Parameter("b", parameter)],
                new MemberModifiers { IsStatic = true, IsIntrinsic = true });
        return new BinaryExpression(HandBuiltModel.Node(), left, kind, Five(), integer)
        {
            Operator = selected,
            ParameterTypes = parameter is null ? null : [parameter, parameter],
        };
    }

    private InvocationExpression Call(IMistType parameter, Expression argument)
    {
        return new InvocationExpression(
            HandBuiltModel.Node(), new TypeReferenceExpression(HandBuiltModel.Node(), integer), [argument], integer, method: null, [parameter]);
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