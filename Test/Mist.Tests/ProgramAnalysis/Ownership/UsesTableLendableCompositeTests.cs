using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.PatternFragments;

namespace Mist.Tests.ProgramAnalysis.Ownership;

[Trait("Tier", "2")]
public sealed class UsesTableLendableCompositeTests
{
    private readonly PatternFragments p = new();
    private readonly UsesFragments u;
    private readonly StructType gauge = HandBuiltModel.OwnedStruct("Gauge");
    private readonly TupleType pair;
    private readonly UnionType optional;

    public UsesTableLendableCompositeTests()
    {
        u = p.U;
        pair = new TupleType([gauge, u.F.Int32]);
        optional = new UnionType([gauge, new StructType("Void", "Standard", new Scope(null), null, null)]);
    }

    [Theory]
    [InlineData("tuple", "Owner", "Copy")]
    [InlineData("tuple", "Borrowed", "Copy")]
    [InlineData("tuple", "Frozen", "Copy")]
    [InlineData("optional", "Owner", "Copy held")]
    [InlineData("struct", "Owner", "Copy held")]
    public void ANameWithNoTierStandsAtItsPlaceOnlyWhereAStructOrADirectUnionOfOneWould(string shape, string tier, string stood)
    {
        var held = u.Local("held", Of(shape), Enum.Parse<Holder>(tier));

        Assert.Equal(stood, u.Stood(UsesFragments.Ref(held)));
    }

    [Theory]
    [InlineData("borrowed", "Copy held")]
    [InlineData("frozen", "Copy held")]
    [InlineData("borrowed ref", "Copy held")]
    [InlineData("readonly ref", "Copy")]
    [InlineData("ref", "Copy")]
    public void ATupleNameStandsAtItsPlaceOnlyWhereItWritesALeaseTier(string tier, string stood)
    {
        var held = u.Written("held", pair, tier);

        Assert.Equal(stood, u.Stood(UsesFragments.Ref(held)));
    }

    [Theory]
    [InlineData("", new string[0])]
    [InlineData("borrowed", new[] { "held:Borrow" })]
    [InlineData("readonly ref", new string[0])]
    public void ATuplePatternNameLendsTheScrutineeOnlyWhenTheScrutineeWritesALeaseTier(string tier, string[] uses)
    {
        var held = tier.Length == 0 ? u.Local("held", pair, Holder.Borrowed) : u.Written("held", pair, tier);
        var pattern = Test(pair, u.Local("copy", pair));
        var whole = p.Is(UsesFragments.Ref(held), pattern);
        var element = Test(gauge, u.Local("first", gauge));
        var parts = p.Is(UsesFragments.Ref(held), Tuple(pair, null, false, element, Any(u.F.Int32)));

        Assert.Equal(uses, UsesFragments.Uses(u.At(pattern, whole, FlowStepKind.Bind)));
        Assert.Equal(uses.Length == 0 ? [] : ["held.0:Borrow"], UsesFragments.Uses(u.At(element, parts, FlowStepKind.Bind)));
    }

    [Theory]
    [InlineData("borrowed", false, new[] { "lender:Borrow" })]
    [InlineData("borrowed", true, new string[0])]
    [InlineData("frozen", true, new string[0])]
    [InlineData("readonly ref", true, new string[0])]
    public void APatternNameIsLentInPlaceOnlyFromALeaseOfItsOwnType(string tier, bool throughField, string[] uses)
    {
        var engine = HandBuiltModel.OwnedStruct("Engine");
        var slot = OwnedSlotFragments.Hold(engine, "G", optional);
        var lender = u.Written("lender", throughField ? engine : optional, tier);
        var bound = Test(optional, u.Local("copy", optional, Holder.Borrowed));
        var test = p.Is(throughField ? OwnedSlotFragments.Access(UsesFragments.Ref(lender), slot) : UsesFragments.Ref(lender), bound);

        Assert.Equal(uses, UsesFragments.Uses(u.At(bound, test, FlowStepKind.Bind)));
    }

    [Theory]
    [InlineData("borrowed", false, true)]
    [InlineData("frozen", false, true)]
    [InlineData("readonly ref", false, false)]
    [InlineData("borrowed", true, false)]
    public void APatternNameIsBoundFromALeaseOnlyWhereTheScrutineeIsALeaseOfItsOwnType(string tier, bool throughField, bool bound)
    {
        var engine = HandBuiltModel.OwnedStruct("Engine");
        var slot = OwnedSlotFragments.Hold(engine, "G", optional);
        var lender = u.Written("lender", throughField ? engine : optional, tier);
        var copy = u.Local("copy", optional, Holder.Borrowed);
        var test = p.Is(throughField ? OwnedSlotFragments.Access(UsesFragments.Ref(lender), slot) : UsesFragments.Ref(lender), Test(optional, copy));

        Assert.Equal(bound, UsesTable.BoundFromLease(copy, u.View(test)));
    }

    [Theory]
    [InlineData("borrowed", new[] { "held:Borrow" })]
    [InlineData("frozen", new[] { "held:Freeze" })]
    [InlineData("readonly ref", new string[0])]
    [InlineData("", new string[0])]
    public void ATupleWithNoTierIsLentOnlyToAParameterThatWritesALeaseTier(string tier, string[] uses)
    {
        var held = u.Local("held", pair);
        var tune = u.Static("Tune", u.F.Int32, new Parameter("t", pair, LendFragments.Tier(tier)));
        var call = UsesFragments.Call(tune, null, UsesFragments.Ref(held));

        Assert.Equal(uses, UsesFragments.Uses(u.At(call)));
    }

    [Fact]
    public void ATupleWithNoTierIsLentForTheLengthOfACallToABorrowedParameter()
    {
        var s = new StatementUsesFragments();
        var tuple = new TupleType([gauge, s.U.F.Int32]);
        var held = s.U.Local("held", tuple);
        var tune = s.U.Static("Tune", s.U.F.Int32, new Parameter("t", tuple, LendFragments.Tier("borrowed")));
        var block = HandBuiltModel.Block(StatementUsesFragments.Run(UsesFragments.Call(tune, null, UsesFragments.Ref(held))),
            StatementUsesFragments.Run(UsesFragments.Call(tune, null, UsesFragments.Ref(held))));

        var called = s.At(FlowStepKind.Evaluate, ((ExpressionStatement)block.Statements[0]).Expression, block);
        var walked = s.Walk(block);

        Assert.Equal(["held:Borrow"], UsesFragments.Uses(called));
        Assert.True(walked.IsClean);
    }

    [Theory]
    [InlineData("tuple", new string[0])]
    [InlineData("struct", new[] { "lease:Borrow" })]
    public void ACompositeLocalWithNoTierCopiesALeaseWhereAStructLocalWouldShareIt(string shape, string[] uses)
    {
        var lease = u.Written("lease", Of(shape), "borrowed");
        var copy = new LocalDeclarationStatement(u.Local("copy", Of(shape)), UsesFragments.Ref(lease));

        Assert.Equal(uses, UsesFragments.Uses(u.At(copy, copy, FlowStepKind.Declare)));
    }

    [Theory]
    [InlineData("borrowed", true)]
    [InlineData("readonly ref", false)]
    public void ATupleNameRefusesRebindingOnlyWhereItWritesALeaseTier(string tier, bool refused)
    {
        var held = u.Written("held", pair, tier);
        var store = OwnedSlotFragments.Assign(UsesFragments.Ref(held), UsesFragments.Ref(u.Local("other", pair)));

        Assert.Equal(refused ? [RowReason.LeaseNameAssigned] : [], UsesFragments.Refused(u.At(store)));
    }

    private IMistType Of(string shape)
    {
        return shape switch
        {
            "tuple" => pair,
            "optional" => optional,
            _ => gauge,
        };
    }
}