using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.StoreFragments;

namespace Mist.Tests.ProgramAnalysis.Ownership;

[Trait("Tier", "2")]
public sealed class UsesTableLiteralRowsTests
{
    private readonly StoreFragments f = new();
    private readonly ResultModel results = new();
    private readonly UsesFragments u;
    private readonly LocalVariable a;
    private readonly LocalVariable g;

    public UsesTableLiteralRowsTests()
    {
        u = f.U;
        a = u.Local("a", u.F.Engine);
        g = u.Local("g", u.Gauge);
    }

    [Fact]
    public void ATupleLiteralMovesEachOwnedElementIntoTheTemporaryItYields()
    {
        var owned = Tuple(UsesFragments.Ref(a), f.One());
        var copies = Tuple(f.One(), f.One());
        var lease = Tuple(UsesFragments.Ref(u.Local("l", u.F.Engine, Holder.Borrowed)), f.One());
        var shared = new TupleLiteralExpression(HandBuiltModel.Node(), [UsesFragments.Ref(a), f.One()], [null, null], new TupleType([u.Top, u.F.Int32]));

        var refused = Assert.Single(f.Walk(lease).Uses);

        Assert.Equal([["a:Move", "+tmp"]], f.Told(owned));
        Assert.Equal("Temporary tmp", f.Stood(owned));
        Assert.Empty(f.At(copies));
        Assert.Equal("Copy", f.Stood(copies));
        Assert.Empty(UsesFragments.Refused(f.At(lease)));
        Assert.Equal((UseAction.Move, Holder.Borrowed), (refused.Use.Action, refused.Holder));
        Assert.Equal([["!Shared"]], f.Told(shared));
        Assert.Same(u.Top, ReportFactFragments.Subject(f.At(shared)));
    }

    [Fact]
    public void AnArrayLiteralAndAnAnonymousObjectRefuseAnOwnedElementAndUseNothingOfIt()
    {
        var array = new ArrayLiteralExpression(HandBuiltModel.Node(), u.Top, [UsesFragments.Ref(a), f.One()], u.Top);
        var anonymous = new AnonymousObjectExpression(HandBuiltModel.Node(), [UsesFragments.Ref(a)], new AnonymousType(["E"], [u.F.Engine]));
        var plain = new ArrayLiteralExpression(HandBuiltModel.Node(), u.F.Int32, [f.One()], u.Top);

        Assert.Equal([["!Shared"]], f.Told(array));
        Assert.Same(array.Elements[0], Assert.Single(Assert.Single(f.At(array)).Refused).At);
        Assert.Equal([["!Shared"]], f.Told(anonymous));
        Assert.Equal("Copy", f.Stood(array));
        Assert.Equal("Copy", f.Stood(anonymous));
        Assert.Empty(f.At(plain));
    }

    [Fact]
    public void AnInterpolatedStringRefusesAnOwnedValueInAHoleAsADotNetMemberOnAnOwnedReceiver()
    {
        var text = f.Text(UsesFragments.Ref(a), f.One());
        var plain = f.Text(f.One());

        Assert.Equal([["!ClrMemberOnOwnedValue"]], f.Told(text));
        Assert.Same(((InterpolatedStringHole)text.Parts[1]).Expression, Assert.Single(Assert.Single(f.At(text)).Refused).At);
        Assert.Empty(f.At(plain));
        Assert.All(text.Parts, part => Assert.Equal("Copy", f.Stood(part, text)));
        Assert.Equal("Copy", f.Stood(text));
    }

    [Fact]
    public void ADefaultOfAnOwnedTypeIsATemporaryItsOwnStepStarts()
    {
        var owned = new DefaultExpression(HandBuiltModel.Node(), u.F.Engine);
        var copy = new DefaultExpression(HandBuiltModel.Node(), u.F.Int32);

        var made = Assert.Single(f.At(owned));

        Assert.Equal(new Place(owned), Assert.Single(made.Starts));
        Assert.Empty(made.Uses);
        Assert.Equal("Temporary tmp", f.Stood(owned));
        Assert.Empty(f.At(copy));
        Assert.Equal("Copy", f.Stood(copy));
    }

    [Fact]
    public void AResultIdentityAndASpreadStandForTheirOperandAndUseNothing()
    {
        var identity = new ResultIdentityExpression(HandBuiltModel.Node(), UsesFragments.Ref(a));
        var spread = new SpreadExpression(HandBuiltModel.Node(), OwnedSlotFragments.Access(UsesFragments.Ref(g), u.Inner), u.F.Engine);

        Assert.Equal("Places a", f.Stood(identity));
        Assert.Equal("Places g.Inner", f.Stood(spread));
        Assert.Empty(f.At(identity));
        Assert.Empty(f.At(spread));
    }

    [Fact]
    public void AResultConstructionMovesAnOwnedPayloadAndIsACopy()
    {
        var owned = new ResultConstructionExpression(HandBuiltModel.Node(), UsesFragments.Ref(a), results.Result(u.F.Engine, results.Text), ResultCase.Success);
        var copy = new ResultConstructionExpression(HandBuiltModel.Node(), f.One(), results.Result(u.F.Int32, results.Text), ResultCase.Success);

        Assert.Equal([["a:Move"]], f.Told(owned));
        Assert.Empty(UsesFragments.Refused(f.At(owned)));
        Assert.Equal("Copy", f.Stood(owned));
        Assert.Empty(f.At(copy));
    }

    [Fact]
    public void APropagationReadsItsOperandForTheTestAndYieldsACopy()
    {
        var plain = results.Propagate(UsesFragments.Ref(new LocalVariable("r", results.Result(results.Integer, results.Text))), null);
        var owned = new ResultPropagationExpression(
            HandBuiltModel.Node(), UsesFragments.Ref(g), plain.Result, plain.Inspection, plain.SuccessCase, plain.FailureCase, plain.ErrorValue, plain.FailureReturn);

        Assert.Empty(f.At(plain));
        Assert.Equal([["g:Read"]], f.Told(owned));
        Assert.Equal("Copy", f.Stood(owned));
        Assert.Equal("Copy", f.Stood(plain.ErrorValue, plain));
        Assert.Equal("Nothing", f.Stood(plain.FailureReturn, plain));
    }

    [Fact]
    public void AFailingPropagationInsideADeclarationEndsItsTemporariesAndPatternNamesAtTheReturnItMakes()
    {
        var n = u.Local("n", u.Gauge, Holder.Frozen);
        var failing = results.Propagate(UsesFragments.Ref(new LocalVariable("r", results.Result(results.Integer, results.Text))), null);
        var matched = new IsPatternExpression(HandBuiltModel.Node(), UsesFragments.Ref(g), PatternFragments.Test(u.Gauge, n), u.F.Int32);
        var join = u.Static("Join", u.F.Int32, UsesFragments.Taking("frozen", u.F.Engine), new Parameter("matched", u.F.Int32), new Parameter("count", results.Integer));
        var declared = StatementUsesFragments.Declare(u.Local("sum", u.F.Int32), UsesFragments.Call(join, null, UsesFragments.New(u.F.Engine, null, []), matched, failing));

        Assert.Equal([[], ["tmp:End"], ["~n"]], f.Told(failing.FailureReturn, declared));
    }
}