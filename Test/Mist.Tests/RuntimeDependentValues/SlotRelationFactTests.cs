using Mist.ProgramAnalysis.Facts;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.RuntimeDependentValues;

/// <summary>
/// A <c>where</c> on slot <c>A</c> that bounds it by a later slot <c>B</c> from above, with <c>A >= 0</c>, makes
/// <c>B >= 0</c> hold wherever <c>B</c> is read (flow-sensitive-refinement-inference Requirement 1.1).
/// </summary>
[Trait("Tier", "1")]
public sealed class SlotRelationFactTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly FactReading reading = new(new LiftedReturns(new FlowGraphs()));
    private readonly MemberType pair;
    private readonly TypeParameter low;
    private readonly TypeParameter high;

    public SlotRelationFactTests()
    {
        pair = HandBuiltSlots.Generic(HandBuiltModel.Class("P<,>"), "A", slots.Int);
        low = pair.TypeParametersList[0];
        high = new TypeParameter("B", 1, pair.Scope, pair) { IsDependent = true, Domain = (MistType)slots.Int };
        pair.TypeParametersList.Add(high);
    }

    private ComparisonPattern AtLeastZero()
    {
        return new ComparisonPattern(HandBuiltModel.Node(), slots.Int, ComparisonKind.GreaterThanOrEqual, HandBuiltModel.Literal(slots.Int, 0L));
    }

    private ComparisonPattern AtMost(TypeParameter bound)
    {
        return new ComparisonPattern(HandBuiltModel.Node(), slots.Int, ComparisonKind.LessThanOrEqual, new TypeReferenceExpression(HandBuiltModel.Node(), bound));
    }

    private static void Where(TypeParameter parameter, Pattern predicate)
    {
        parameter.RefinementNode = HandBuiltModel.Node();
        parameter.Refinement = predicate;
    }

    private static Proof NonNegative(FactState state, Term value)
    {
        var denial = ContractReader.Denial(new Requirement(Admitted.AtLeast(0), []), value, _ => null)!;
        return Chain.Prove(state.Bag, denial, value.Variables.ToHashSet());
    }

    private Proof BareSymbol(TypeParameter read)
    {
        var state = FactState.Empty;
        var value = reading.Symbol(ref state, new SymbolicBound(read.Name, ComparisonKind.Equal) { Named = read })!;
        return NonNegative(state, value);
    }

    private Proof BareRead(TypeParameter read)
    {
        var state = FactState.Empty;
        var value = reading.Read(ref state, new TypeReferenceExpression(HandBuiltModel.Node(), read));
        return NonNegative(state, value);
    }

    [Fact]
    public void AWhereOnAnEarlierSlotThatNamesALaterOneIsAFactWhereverTheLaterIsRead()
    {
        Where(low, new ConjunctionPattern(HandBuiltModel.Node(), slots.Int, [AtLeastZero(), AtMost(high)]));

        _ = Assert.IsType<Proven>(BareSymbol(high));
        _ = Assert.IsType<Proven>(BareRead(high));
        _ = Assert.IsType<Proven>(BareRead(low));
    }

    [Fact]
    public void ARelationWithoutAFloorProvesNothingOfTheSlotItBounds()
    {
        Where(low, AtMost(high));

        _ = Assert.IsType<Refuted>(BareSymbol(high));
        _ = Assert.IsType<Refuted>(BareRead(high));
    }

    [Fact]
    public void AMethodSlotsWhereNamingItsOwnersSlotIsNoFactOfTheOwnersSlot()
    {
        var method = new Method("Take", slots.Int, [], new MemberModifiers());
        var taken = new TypeParameter("T", 0, pair.Scope, pair) { IsDependent = true, Domain = (MistType)slots.Int, DeclaringMethod = method };
        method.TypeParametersList.Add(taken);
        Where(taken, new ConjunctionPattern(HandBuiltModel.Node(), slots.Int, [AtLeastZero(), AtMost(high)]));

        _ = Assert.IsType<Refuted>(BareRead(high));
    }
}