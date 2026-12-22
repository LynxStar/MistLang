using Mist.ProgramAnalysis.Facts;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.RuntimeDependentValues;

/// <summary>
/// The fit judgement is not asked of a closing whose slot argument the closing's own rule,
/// <see cref="RefinementAnalyzer.DependentFinding"/>, refuses: that closing is reported once where it is written
/// (MIST-2251). A closing whose argument its slot admits still owes the fit, and is refused with the refinement form.
/// </summary>
[Trait("Tier", "1")]
public sealed class RefusedClosingFitDecisionTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly FactReading reading = new(new LiftedReturns());
    private readonly MemberType cell;
    private readonly TypeParameter n;

    public RefusedClosingFitDecisionTests()
    {
        cell = HandBuiltSlots.Generic(HandBuiltModel.Class("Cell<>"), "N", slots.ZeroOrPositive);
        n = cell.TypeParametersList[0];
    }

    private RefinementArgument Refinement(RefinedType refinement)
    {
        return slots.Refinements.Built.Interner.GetOrCreateRefinement(slots.Int, refinement, null);
    }

    private UnprovenSlot? Judge(IMistType source, IMistType target)
    {
        return SlotIdentity.Judge(FactState.Empty, slots.Closed(cell, source), slots.Closed(cell, target), through: null, reading);
    }

    [Fact]
    public void ATargetWhoseRefinementLiesOutsideTheSlotsDomainOwesNoFit()
    {
        var negative = Refinement(slots.Refinements.Refine(slots.Int, ComparisonKind.LessThan, 0L, "Neg"));

        Assert.Equal("MIST0280", RefinementAnalyzer.DependentFinding(n, negative)?.Number.Value);
        Assert.Null(Judge(slots.Literal(1), negative));
    }

    [Fact]
    public void ASourceWhoseLiteralBreaksTheSlotsContractOwesNoFit()
    {
        Assert.Equal("MIST0278", RefinementAnalyzer.DependentFinding(n, slots.Literal(-1))?.Number.Value);
        Assert.Null(Judge(slots.Literal(-1), Refinement(slots.ZeroOrPositive)));
    }

    [Fact]
    public void AClosingItsSlotAdmitsStillOwesTheFit()
    {
        var range = Refinement(slots.Refinements.Between(slots.Int, 11L, 29L, "Range"));

        Assert.Null(RefinementAnalyzer.DependentFinding(n, range));

        var unproven = Judge(slots.Literal(5), range);

        Assert.Equal(("5", "int >= 11 and <= 29"), (unproven?.Left, unproven?.Refinement));
    }
}