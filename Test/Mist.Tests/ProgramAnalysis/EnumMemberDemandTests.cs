using Mist.ProgramAnalysis;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class EnumMemberDemandTests
{
    private static EnumDemandGroups Groups { get; } = new(_ => false);
    private readonly ClassType integer = new HandBuiltModel().Type("Int32");
    private readonly EnumType x;
    private readonly EnumType y;

    public EnumMemberDemandTests()
    {
        x = Enum("X");
        y = Enum("Y");
    }

    [Fact]
    public void AConstantEnumCannotCloseAnInitializationCycle()
    {
        var r = Member(x, "R", Five());
        var q = Member(y, "Q", Read(x, r));
        _ = Member(x, "P", Call(Read(y, q)));
        var groups = new EnumDemandGroups(type => ReferenceEquals(type, y));

        Assert.Null(groups.Of(x, new HashSet<MemberAccessExpression>()));
        Assert.Null(groups.Of(y, new HashSet<MemberAccessExpression>()));
    }

    [Fact]
    public void EnumsThatReadEachOtherAndBothComputeAreAGroup()
    {
        var (p, r) = (Member(x, "P"), Member(x, "R", Call(Five())));
        p.Value = Read(y, Member(y, "Q", Call(Five())));
        _ = Member(y, "S", Read(x, r));

        Assert.Equal(new HashSet<EnumType> { x, y }, Demand(x)?.Enums);
        Assert.Equal(new HashSet<EnumType> { x, y }, Demand(y)?.Enums);
    }

    [Fact]
    public void EnumsThatWritingOutSeparatesAreNoGroup()
    {
        var (p, r) = (Member(x, "P"), Member(x, "R", Five()));
        p.Value = Read(y, Member(y, "Q", Read(x, r)));

        Assert.Null(Demand(x));
        Assert.Null(Demand(y));
    }

    [Fact]
    public void AnEnumOnlyReadOneWayIsNoGroup()
    {
        _ = Member(x, "P", Call(Read(y, Member(y, "Q", Call(Five())))));

        Assert.Null(Demand(x));
        Assert.Null(Demand(y));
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

        Assert.Equal(new HashSet<EnumType> { x, y }, Demand(y)?.Enums);
        Assert.Null(Demand(w));
    }

    [Fact]
    public void AnEnumThatOneLooksAValueUpInAndThatReadsItIsAGroup()
    {
        var r = Member(x, "R", Call(Five()));
        _ = Member(x, "P", Call(Lookup(y)));
        _ = Member(y, "Q", Call(Read(x, r)));

        Assert.Equal(new HashSet<EnumType> { x, y }, Demand(x)?.Enums);
        Assert.Equal(new HashSet<EnumType> { x, y }, Demand(y)?.Enums);
    }

    [Fact]
    public void AnEnumThatOneReadsInsideALambdaAndThatReadsItIsAGroup()
    {
        var (p, r) = (Member(x, "P"), Member(x, "R", Call(Five())));
        var q = Member(y, "Q", Read(x, r));
        p.Value = Call(Lambda(Read(y, q)));
        var s = Member(y, "S", Call(Read(x, p)));

        Assert.Equal(new HashSet<EnumType> { x, y }, Demand(x)?.Enums);
        Assert.Equal(new HashSet<EnumType> { x, y }, Demand(y)?.Enums);
        Assert.Equal([new EnumBlocker(p, EnumReadKind.Converted)], Demand(y)!.Waits!.Blockers(s));
        Assert.Empty(Demand(x)!.Ahead(p));
    }

    [Fact]
    public void AnEnumAnArgumentReadsBeforeAnyEffectIsInitializedAheadOfTheCall()
    {
        var q = Member(y, "Q", Call(Read(x, Member(x, "R", Call(Five())))));
        _ = Member(x, "P", Choice(Five(), Read(y, q)));

        Assert.Equal([x], Demand(y)!.Ahead(q));
    }

    [Fact]
    public void AnEnumAValueReadsAfterACallIsNotInitializedAheadOfTheCall()
    {
        var q = Member(y, "Q", Call(Call(Five()), Read(x, Member(x, "R", Call(Five())))));
        _ = Member(x, "P", Choice(Five(), Read(y, q)));

        Assert.Empty(Demand(y)!.Ahead(q));
    }

    [Fact]
    public void AnEnumThatCannotFinishWithoutTheMemberIsInitializedAheadOfEvenACall()
    {
        var q = Member(y, "Q", Call(Call(Five()), Read(x, Member(x, "R", Call(Five())))));
        _ = Member(x, "P", Read(y, q));

        Assert.Equal([x], Demand(y)!.Ahead(q));
    }

    [Fact]
    public void AnEnumReachedThroughAnotherThatCannotFinishWithoutTheMemberIsInitializedAheadOfIt()
    {
        var z = Enum("Z");
        var q = Member(y, "Q", Call(Call(Five()), Read(z, Member(z, "K", Call(Read(x, Member(x, "R", Call(Five()))))))));
        _ = Member(x, "P", Call(Read(y, q)));

        Assert.Equal([x], Demand(y)!.Ahead(q));
    }

    [Fact]
    public void AnEnumLookedUpInBeforeAReadIsInitializedAheadOfTheEnumRead()
    {
        var w = Enum("W");
        _ = Member(w, "B", Call(Five()));
        var q = Member(y, "Q", Call(Lookup(w), Read(x, Member(x, "R", Call(Five())))));
        _ = Member(x, "P", Choice(Five(), Read(y, q)));

        Assert.Equal([w, x], Demand(y)!.Ahead(q));
    }

    [Fact]
    public void NothingIsInitializedAheadOfAValueWhoseLookupLeadsBackToTheGroup()
    {
        var w = Enum("W");
        var r = Member(x, "R", Five());
        _ = Member(w, "B", Call(Read(x, r)));
        var q = Member(y, "Q", Call(Lookup(w), Read(x, r)));
        _ = Member(x, "P", Call(y, Read(y, q)));

        Assert.Empty(Demand(y)!.Ahead(q));
    }

    [Fact]
    public void AMemberALookupLeadsBackToIsLeftToItsInitializer()
    {
        var (looksUp, five) = (Member(x, "V"), Member(y, "B", Five()));
        looksUp.Value = Fallback(Lookup(y), Read(y, five));
        var p = Member(x, "P", Read(x, looksUp));
        var q = Member(y, "Q", Call(x, Read(x, p)));
        var demand = Demand(x)!;

        Assert.False(demand.IsRepeatable(looksUp));
        Assert.All([looksUp, p, q], member => Assert.False(demand.IsMadeWhereRead(member)));
        Assert.True(demand.IsMadeWhereRead(five));
    }

    [Fact]
    public void EnumsThatOnlyAKeptVariantHoldsTogetherAreAGroup()
    {
        var r = Member(x, "R", Five());
        _ = Member(x, "P", Call(y, Read(y, Member(y, "Q", Read(x, r)))));
        _ = Member(y, "S", Call(Read(x, r)));

        Assert.Equal(new HashSet<EnumType> { x, y }, Demand(x)?.Enums);
    }

    [Fact]
    public void AMemberTestedByAPatternIsRepeatableAndHoldsTheEnumsTogether()
    {
        var (p, r) = (Member(x, "P"), Member(x, "R", Five()));
        var q = Member(y, "Q", Read(x, r));
        p.Value = Choice(Read(y, q), Five());

        Assert.Equal(new HashSet<EnumType> { x, y }, Demand(x)?.Enums);
        Assert.True(Demand(x)!.IsRepeatable(p));
        Assert.True(Demand(y)!.IsRepeatable(q));
    }

    [Fact]
    public void AMemberThatCallsOrThatAnArmLeadsBackToIsNotRepeatable()
    {
        var (p, called) = (Member(x, "P"), Member(x, "R", Call(Five())));
        var q = Member(y, "Q", Choice(Five(), Read(x, p)));
        p.Value = Choice(Read(y, q), Five());

        _ = Member(y, "S", Read(x, called));
        var demand = Demand(x)!;

        Assert.False(demand.IsRepeatable(called));
        Assert.False(demand.IsRepeatable(p));
        Assert.Empty(demand.Ahead(p));
    }

    [Fact]
    public void AValueThatConvertsAMemberThatCallsWaitsForIt()
    {
        var (p, r) = (Member(x, "P"), Member(x, "R", Call(Five())));
        var q = Member(y, "Q", Call(Call(Five()), Read(x, r)));
        p.Value = Call(Read(y, q));
        var waits = Demand(x)!.Waits!;

        Assert.Equal([new EnumBlocker(q, EnumReadKind.Converted)], waits.Blockers(p));
        Assert.Equal([new EnumBlocker(r, EnumReadKind.Converted)], waits.Blockers(q));
        Assert.Equal([p], waits.Waiting(q));
        Assert.False(waits.CanWait(r));
    }

    [Fact]
    public void AValueThatConvertsAMemberThatWaitsWaitsForItToo()
    {
        var (p, r) = (Member(x, "P"), Member(x, "R", Call(Five())));
        var q = Member(y, "Q", Call(Read(x, r)));
        p.Value = Read(y, q);
        var s = Member(y, "S", Call(Read(x, p)));
        var demand = Demand(x)!;

        Assert.True(demand.IsRepeatable(p));
        Assert.Equal([new EnumBlocker(p, EnumReadKind.Converted)], demand.Waits!.Blockers(s));
        Assert.Equal([s], demand.Waits!.Waiting(p));
    }

    [Fact]
    public void AValueWaitsForAMemberThatAMemberWrittenOutInItConverts()
    {
        var (p, r) = (Member(x, "P"), Member(x, "R", Call(Five())));
        var q = Member(y, "Q", Call(Choice(Five(), Read(x, r))));
        p.Value = Read(y, Member(y, "S", Sum(Read(y, q), Read(x, r))));

        Assert.Equal([new EnumBlocker(q, EnumReadKind.Converted), new EnumBlocker(r, EnumReadKind.Converted)], Demand(x)!.Waits!.Blockers(p));
    }

    [Fact]
    public void AValueWaitsForAMemberItKeepsOnlyWhereMakingThatWouldStopAndForOneItMayReadOnlyOnceAnotherWaits()
    {
        var (p, r) = (Member(x, "P"), Member(x, "R", Call(Five())));
        var q = Member(y, "Q", Call(Choice(Five(), Read(x, r))));
        p.Value = Call(Read(y, q));
        var (keepsWaiting, keepsBusy) = (Member(x, "T", Call(x, Read(x, p))), Member(x, "U", Call(y, Read(y, q))));
        var (picks, defers) = (Member(x, "V", Call(Choice(Five(), Read(x, p)))), Member(x, "W", Call(Lambda(Read(x, p)))));
        var waits = Demand(x)!.Waits!;

        Assert.Equal([new EnumBlocker(p, EnumReadKind.Kept)], waits.Blockers(keepsWaiting));
        Assert.Equal([new EnumBlocker(q, EnumReadKind.Possible)], waits.Blockers(keepsBusy));
        Assert.All([picks, defers], member => Assert.Equal([new EnumBlocker(p, EnumReadKind.Possible)], waits.Blockers(member)));
        Assert.Equal([keepsWaiting, picks, defers], waits.Waiting(p));
    }

    [Fact]
    public void AMemberMayBeLeftUnsetWhetherItsValueCertainlyReadsWhatItWaitsForOrOnlyMay()
    {
        var (p, r) = (Member(x, "P"), Member(x, "R", Call(Five())));
        var q = Member(y, "Q", Call(Choice(Five(), Read(x, r))));
        p.Value = Call(Read(y, q));
        var picks = Member(x, "T", Call(Choice(Five(), Read(y, q))));

        Assert.True(Groups.MayBeLeftUnset(x, p));
        Assert.True(Groups.MayBeLeftUnset(x, picks));
        Assert.False(Groups.MayBeLeftUnset(x, r));
    }

    [Fact]
    public void AMemberReadOnAnotherThreadIsOnlyOneTheValueMayWaitFor()
    {
        var (p, r) = (Member(x, "P"), Member(x, "R", Call(Five())));
        var q = Member(y, "Q", Call(Choice(Five(), Read(x, r))));
        p.Value = Call(Read(y, q));
        var block = Member(x, "T", Call(Block(Number(Read(y, q)))));
        var lifted = Member(x, "U", Call(Async(Call(Read(y, q)), isLift: true)));
        var looksUp = Member(x, "V", Call(Block(Lookup(y))));
        var awaited = Member(x, "W", Call(Async(Call(Read(y, q)), isLift: false)));
        var waits = Demand(x)!.Waits!;

        Assert.All([block, lifted], member => Assert.Equal([new EnumBlocker(q, EnumReadKind.Possible)], waits.Blockers(member)));
        Assert.Empty(waits.Blockers(looksUp));
        Assert.Equal([new EnumBlocker(q, EnumReadKind.Converted)], waits.Blockers(awaited));
    }

    [Fact]
    public void NoValueWaitsWhereOnlyAnotherThreadConvertsAMember()
    {
        var (p, r) = (Member(x, "P"), Member(x, "R", Call(Five())));
        var q = Member(y, "Q", Call(Choice(Five(), Read(x, r))));
        p.Value = Call(Block(Number(Read(y, q))));

        Assert.Null(Demand(x)!.Waits);
    }

    [Fact]
    public void AValueThatLooksUpWaitsForTheFirstVariantAndMayForTheRest()
    {
        var r = Member(x, "R", Call(Five()));
        var (q, s) = (Member(y, "Q", Call(Read(x, r))), Member(y, "S", Call(Five())));
        var p = Member(x, "P", Call(Lookup(y)));
        var waits = Demand(x)!.Waits!;

        Assert.Equal([new EnumBlocker(q, EnumReadKind.Converted)], waits.Blockers(p));
        Assert.Equal([y], waits.Lookups(p));
        Assert.Equal([p], waits.Lookers(y));
        Assert.Equal([q, s], waits.Unset(y));
    }

    [Fact]
    public void NoValueWaitsWhereNoneConvertsAMemberThatIsMadeOnce()
    {
        var p = Member(x, "P");
        var q = Member(y, "Q", Call(x, Read(x, p)));
        p.Value = Call(y, Read(y, q));

        Assert.Null(Demand(x)!.Waits);
    }

    private static EnumMemberDemand? Demand(EnumType type)
    {
        return Groups.Of(type, EnumMemberInlining.Of(type));
    }

    private CastExpression Lookup(EnumType type)
    {
        return new CastExpression(HandBuiltModel.Node(), Five(), type, [], integer);
    }

    private static LambdaExpression Lambda(Expression result)
    {
        return new LambdaExpression(HandBuiltModel.Node(), [], result, null, false, result.Type);
    }

    private AsyncBlockExpression Block(Expression result)
    {
        return new AsyncBlockExpression(HandBuiltModel.Node(), HandBuiltModel.Block(new ReturnStatement(result, integer)), integer, false);
    }

    private AsyncExpression Async(Expression operand, bool isLift)
    {
        return new AsyncExpression(HandBuiltModel.Node(), operand, integer, isLift);
    }

    private BinaryExpression Sum(Expression left, Expression right)
    {
        return new BinaryExpression(HandBuiltModel.Node(), Number(left), BinaryOperatorKind.Add, Number(right), integer);
    }

    private CastExpression Number(Expression value)
    {
        return new CastExpression(HandBuiltModel.Node(), value, integer, [], integer);
    }

    private static CoalesceExpression Fallback(Expression left, Expression right)
    {
        return new CoalesceExpression(HandBuiltModel.Node(), left, right, right.Type);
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
        var method = new Method("Of", integer, [], new MemberModifiers { IsStatic = true });
        var callee = new MemberAccessExpression(HandBuiltModel.Node(), new TypeReferenceExpression(HandBuiltModel.Node(), integer), method.Name, integer);
        return new InvocationExpression(HandBuiltModel.Node(), callee, arguments, integer, method, [.. arguments.Select(_ => parameter)]);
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