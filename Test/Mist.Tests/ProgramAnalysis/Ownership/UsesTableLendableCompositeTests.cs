using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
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
        optional = new UnionType([gauge, HandBuiltModel.Struct("Void")]);
    }

    [Theory]
    [InlineData("tuple", "Owner", "Copy")]
    [InlineData("tuple", "Borrowed", "Copy held")]
    [InlineData("tuple", "Frozen", "Copy held")]
    [InlineData("optional", "Owner", "Copy held")]
    [InlineData("struct", "Owner", "Copy held")]
    public void ANameWithNoTierStandsAtItsPlaceOnlyWhereAStructOrADirectUnionOfOneWould(string shape, string tier, string stood)
    {
        var held = u.Local("held", Of(shape), Enum.Parse<Holder>(tier));

        Assert.Equal(stood, u.Stood(UsesFragments.Ref(held)));
    }

    [Theory]
    [InlineData(false, new string[0])]
    [InlineData(true, new[] { "held:Borrow" })]
    public void ATuplePatternNameLendsTheScrutineeOnlyWhenTheScrutineeHoldsALease(bool lease, string[] uses)
    {
        var held = u.Local("held", pair, lease ? Holder.Borrowed : Holder.Owner);
        var pattern = Test(pair, u.Local("copy", pair));
        var whole = p.Is(UsesFragments.Ref(held), pattern);
        var element = Test(gauge, u.Local("first", gauge));
        var parts = p.Is(UsesFragments.Ref(held), Tuple(pair, null, false, element, Any(u.F.Int32)));

        Assert.Equal(uses, UsesFragments.Uses(u.At(pattern, whole, FlowStepKind.Bind)));
        Assert.Equal(lease ? ["held.0:Borrow"] : [], UsesFragments.Uses(u.At(element, parts, FlowStepKind.Bind)));
    }

    [Fact]
    public void ATupleWithNoTierIsLentForTheLengthOfACallToABorrowedParameter()
    {
        var held = u.Local("held", pair);
        var tune = u.Static("Tune", u.F.Int32, new Parameter("t", pair, new ParameterModifier(false, false, OwnershipKind.Borrowed)));
        var call = UsesFragments.Call(tune, null, UsesFragments.Ref(held));

        Assert.Equal(["held:Borrow"], UsesFragments.Uses(u.At(call)));
    }

    [Theory]
    [InlineData("tuple", new string[0])]
    [InlineData("struct", new[] { "lease:Borrow" })]
    public void ACompositeLocalWithNoTierCopiesALeaseWhereAStructLocalWouldShareIt(string shape, string[] uses)
    {
        var lease = u.Local("lease", Of(shape), Holder.Borrowed);
        var copy = new LocalDeclarationStatement(u.Local("copy", Of(shape)), UsesFragments.Ref(lease));

        Assert.Equal(uses, UsesFragments.Uses(u.At(copy, copy, FlowStepKind.Declare)));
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