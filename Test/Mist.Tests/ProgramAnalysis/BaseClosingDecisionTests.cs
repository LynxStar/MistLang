using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class BaseClosingDecisionTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly MemberType ring;
    private readonly IMistType refinement;

    public BaseClosingDecisionTests()
    {
        ring = HandBuiltSlots.Generic(HandBuiltModel.Class("Ring<>"), "Capacity", slots.ZeroOrPositive);
        refinement = slots.Refinements.Built.Interner.GetOrCreateRefinement(
            slots.Int, slots.Refinements.Between(slots.Int, 11L, 29L, "Range"), slots.ZeroOrPositive);
    }

    private static AbstractType Abstract(string name)
    {
        return new AbstractType(name, "Probe", new Scope(null), null, null);
    }

    [Fact]
    public void ABaseWrittenWithARefinementOrUnknownNamesNoValueOfItsSlot()
    {
        foreach(var argument in new[] { refinement, UnknownType.Instance })
        {
            var closing = slots.Closed(ring, argument);

            Assert.Equal((closing, ring.TypeParametersList[0]), BaseClosings.WithoutValue(closing));
        }
    }

    [Fact]
    public void ABaseWrittenWithALiteralOrTheDerivingTypesOwnParameterNamesOne()
    {
        Assert.Null(BaseClosings.WithoutValue(slots.Closed(ring, slots.Literal(15))));
        Assert.Null(BaseClosings.WithoutValue(slots.Closed(ring, slots.Dependent("M"))));
        Assert.Null(BaseClosings.WithoutValue(HandBuiltModel.Class("Plain")));
    }

    [Fact]
    public void AClosingInsideABasesTypeArgumentIsNoBase()
    {
        var box = HandBuiltModel.Class("Box<>");
        box.TypeParametersList.Add(new TypeParameter("T", 0, box.Scope, box));

        Assert.Null(BaseClosings.WithoutValue(slots.Closed(box, slots.Closed(ring, refinement))));
    }

    [Fact]
    public void AnAbstractIsJudgedByTheClosingsItDerivesFrom()
    {
        var sized = HandBuiltSlots.Generic(Abstract("ISized<>"), "N", slots.ZeroOrPositive);
        var pinned = Abstract("IPinned");
        pinned.BaseAbstractTypes.Add(slots.Closed(sized, slots.Literal(4)));
        var ranged = Abstract("IRanged");
        ranged.BaseAbstractTypes.AddRange([pinned, slots.Closed(sized, refinement)]);

        Assert.Null(BaseClosings.WithoutValue(pinned));
        Assert.Equal((slots.Closed(sized, refinement), sized.TypeParametersList[0]), BaseClosings.WithoutValue(ranged));
    }

    [Fact]
    public void AConcreteBaseAnswersForItsOwnDeclaration()
    {
        var derived = HandBuiltModel.Class("Fixed");
        derived.BaseType = slots.Closed(ring, refinement);

        Assert.Null(BaseClosings.WithoutValue(derived));
    }

    [Fact]
    public void AnAbstractThatDerivesFromItselfEndsTheWalk()
    {
        var cycle = Abstract("ICycle");
        cycle.BaseAbstractTypes.Add(cycle);

        Assert.Null(BaseClosings.WithoutValue(cycle));
    }
}