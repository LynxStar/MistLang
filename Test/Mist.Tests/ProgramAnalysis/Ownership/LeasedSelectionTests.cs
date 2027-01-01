using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.PatternFragments;
using static Mist.Tests.Helpers.StatementUsesFragments;
using static Mist.Tests.Helpers.UsesFragments;

namespace Mist.Tests.ProgramAnalysis.Ownership;

// A name an arm lends over a selection that is no one place is a Lease of each value the selection may be
// (ownership-v3 10.1), and nothing is moved out of a Lease (21.3).
[Trait("Tier", "2")]
public sealed class LeasedSelectionTests
{
    private readonly StoreFragments f = new();
    private readonly UsesFragments u;
    private readonly LocalVariable value;
    private readonly LocalVariable k;
    private readonly LocalVariable e;

    public LeasedSelectionTests()
    {
        u = f.U;
        value = u.Local("value", u.Gauge);
        k = u.Local("k", u.F.Int32);
        e = u.Local("e", u.Gauge, Holder.Borrowed);
    }

    [Theory]
    [InlineData("local")]
    [InlineData("argument")]
    [InlineData("return")]
    [InlineData("owned arm")]
    [InlineData("is owned")]
    [InlineData("assignment")]
    public void AConsumerOfTheLeaseIsRefusedAMoveOfItsName(string consumer)
    {
        var yielded = Yielding(Mixed(u.Gauge), e);

        var refused = Assert.Single(f.Walk(Body(Consuming(consumer, yielded))).Uses);

        Assert.Equal((new Place(e), UseAction.Move, Holder.Borrowed), (refused.Use.Place, refused.Use.Action, refused.Holder));
    }

    [Theory]
    [InlineData("fresh or local")]
    [InlineData("coalesced")]
    [InlineData("two locals")]
    [InlineData("inner arm's name")]
    public void ASelectionThatIsNoOnePlaceLendsItsNameWhateverItSelectsFrom(string selection)
    {
        var refused = Assert.Single(f.Walk(Body(Consuming("argument", Yielding(Selected(selection), e)))).Uses);

        Assert.Equal((new Place(e), UseAction.Move), (refused.Use.Place, refused.Use.Action));
    }

    [Theory]
    [InlineData("frozen")]
    [InlineData("borrowed")]
    public void TheSameSelectionIsLentAndItsLocalStaysUsable(string tier)
    {
        var lent = Run(Call(f.S.Sink(tier, u.Gauge), null, Yielding(Mixed(u.Gauge), e)));
        var after = Run(Call(f.S.Sink("owned", u.Gauge), null, Ref(value)));

        var walked = f.Walk(Body(lent, after));

        Assert.Empty(walked.Uses);
        Assert.Empty(walked.Rows);
    }

    [Theory]
    [InlineData("local")]
    [InlineData("argument")]
    [InlineData("return")]
    [InlineData("owned arm")]
    [InlineData("is owned")]
    public void ASelectionOfFreshValuesIsTakenByEveryConsumer(string consumer)
    {
        var owner = u.Local("e", u.Gauge);
        var fresh = Switch(Ref(k), u.Gauge, Arm(Test(u.F.Int32), Made(u.Gauge)), Arm(Any(u.F.Int32), Made(u.Gauge)));

        var walked = f.Walk(Body(Consuming(consumer, Yielding(fresh, owner))));

        Assert.Empty(walked.Uses);
        Assert.Empty(walked.Rows);
    }

    [Fact]
    public void ANameLentByOnePlaceStandsForThatPlaceAndMovesIt()
    {
        var after = Ref(value);
        var look = Run(Call(f.S.Sink("frozen", u.Gauge), null, after));

        var refused = Assert.Single(f.Walk(Body(Consuming("argument", Yielding(Ref(value), e)), look)).Uses);

        Assert.Equal((after, new Place(value)), (refused.Use.At, refused.Moved));
    }

    [Fact]
    public void AnInsertedCloneOfTheLeaseCopiesItAndMovesNothing()
    {
        var name = u.Local("e", u.F.Engine, Holder.Borrowed);
        var source = u.Local("engine", u.F.Engine);
        var selection = Switch(Ref(k), u.F.Engine, Arm(Test(u.F.Int32), Made(u.F.Engine)), Arm(Any(u.F.Int32), Ref(source)));
        var copy = new CloneExpression(HandBuiltModel.Node(), Yielding(selection, name));
        var after = Run(Call(f.S.Sink("owned", u.F.Engine), null, Ref(source)));

        var walked = f.Walk(HandBuiltModel.Block(Declare(source, Made(u.F.Engine)), Run(Call(f.S.Sink("owned", u.F.Engine), null, copy)), after));

        Assert.Empty(walked.Uses);
        Assert.Empty(walked.Rows);
    }

    [Fact]
    public void ALocalDeclaredFromTheLeaseIsInferredAsALeaseOfIt()
    {
        var g = new LocalVariable("g", u.Gauge);
        var name = new LocalVariable("e", u.Gauge);
        var held = new LocalVariable("value", u.Gauge);
        var other = new LocalVariable("other", u.Gauge);
        var selector = LendFragments.Parameter("k", u.F.Int32, default);
        var selection = Switch(Ref(selector), u.Gauge, Arm(Test(u.F.Int32), Ref(other)), Arm(Any(u.F.Int32), Ref(held)));
        var body = HandBuiltModel.Block(Declare(held, Made(u.Gauge)), Declare(other, Made(u.Gauge)), Declare(g, Yielding(selection, name)));
        var view = f.View(body);

        var findings = BodyCheck.Check(new FlowGraphs(),
            new CheckedBody(f.S.Sink("owned", u.Gauge), [body], Holder.Borrowed) { Body = body, Parameters = [selector] }, view.Signatures, view.Clones);

        Assert.Equal(Holder.Borrowed, findings.Annotation.Tiers[g]);
        Assert.Empty(findings.Uses);
    }

    private static NewExpression Made(IMistType type)
    {
        return New(type, null, []);
    }

    private static SwitchExpression Yielding(Expression scrutinee, LocalVariable name)
    {
        return Switch(scrutinee, scrutinee.Type, Arm(Any(scrutinee.Type, name), Ref(name)));
    }

    private SwitchExpression Mixed(IMistType type)
    {
        return Switch(Ref(k), type, Arm(Test(u.F.Int32), Made(type)), Arm(Any(u.F.Int32), Ref(value)));
    }

    private Expression Selected(string selection)
    {
        var other = u.Local("other", u.Gauge);
        var inner = u.Local("d", u.Gauge, Holder.Borrowed);

        return selection switch
        {
            "coalesced" => StoreFragments.Coalesce(Ref(value), Made(u.Gauge)),
            "two locals" => Switch(Ref(k), u.Gauge, Arm(Test(u.F.Int32), Ref(other)), Arm(Any(u.F.Int32), Ref(value))),
            "inner arm's name" => Yielding(Mixed(u.Gauge), inner),
            _ => Mixed(u.Gauge),
        };
    }

    private Statement Consuming(string consumer, Expression taken)
    {
        var g = u.Local("g", u.Gauge);
        var pattern = Test(u.Gauge, g, moves: true);

        return consumer switch
        {
            "local" => Declare(g, taken),
            "argument" => Run(Call(f.S.Sink("owned", u.Gauge), null, taken)),
            "return" => new ReturnStatement(taken, u.Gauge),
            "owned arm" => Run(Switch(taken, u.F.Int32, Arm(pattern, f.One()))),
            "is owned" => Run(f.Is(taken, pattern)),
            _ => Run(StoreFragments.Assign(Ref(u.Local("slot", u.Gauge)), taken)),
        };
    }

    private Block Body(params Statement[] statements)
    {
        return HandBuiltModel.Block([Declare(value, Made(u.Gauge)), .. statements]);
    }
}