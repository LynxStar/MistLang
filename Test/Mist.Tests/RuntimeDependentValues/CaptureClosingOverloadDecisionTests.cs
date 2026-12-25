using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.RuntimeDependentValues;

[Trait("Tier", "1")]
public sealed class CaptureClosingOverloadDecisionTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly MemberType ring;
    private readonly ClassType clrObject = new("Object", "System", new Scope(null), null, null);
    private readonly Method takeRing;
    private readonly Method takeObject;
    private readonly Method takeString;

    public CaptureClosingOverloadDecisionTests()
    {
        ring = HandBuiltSlots.Generic(HandBuiltModel.Class("Ring<>"), "N", slots.ZeroOrPositive);
        takeRing = Function("Take", slots.Closed(ring, ring.TypeParametersList[0]));
        takeObject = Function("Take", clrObject);
        takeString = Function("Take", slots.Refinements.String);
    }

    private TypeInterner Interner => slots.Refinements.Built.Interner;

    private static Method Function(string name, params IMistType[] parameters)
    {
        return new(name, HandBuiltModel.Class("Result"), parameters.Select((type, i) => new Parameter($"p{i}", type)).ToList(), new MemberModifiers())
        {
            Scope = new Scope(null),
        };
    }

    private ConstructedType AtCapture(string name)
    {
        return slots.Closed(ring, slots.Capture(new LocalVariable(name, slots.Int)).Value);
    }

    private Method? Chosen(IReadOnlyList<Method> candidates, ConstructedType? receiver, params IMistType[] argumentTypes)
    {
        IReadOnlyList<Expression> arguments = [.. argumentTypes.Select((type, i) => HandBuiltRefinements.Local(type, $"a{i}"))];

        return OverloadResolution.Select(candidates, arguments, receiver, null, Interner).Selected;
    }

    [Fact]
    public void AMemberTakingTheReceiversOwnClosingIsChosenOverObjectWhereTheSlotsAreCaptures()
    {
        Assert.Same(takeRing, Chosen([takeRing, takeObject], AtCapture("r.N"), AtCapture("x")));
        Assert.Same(takeRing, Chosen([takeObject, takeRing], AtCapture("r.N"), AtCapture("x")));
    }

    [Fact]
    public void AMemberTakingTheReceiversOwnClosingIsChosenBesideOneTheArgumentCannotReach()
    {
        Assert.Same(takeRing, Chosen([takeRing, takeString], AtCapture("r.N"), AtCapture("x")));
    }

    [Fact]
    public void ALiteralAgainstACaptureOwesProofAndIsChosenForStageFiveToJudge()
    {
        Assert.Same(takeRing, Chosen([takeRing, takeObject], slots.Closed(ring, slots.Literal(5)), AtCapture("x")));
    }

    [Fact]
    public void TwoDifferentLiteralsOweNoProofSoTheMemberTakingTheClosingDoesNotApply()
    {
        Assert.Same(takeObject, Chosen([takeRing, takeObject], slots.Closed(ring, slots.Literal(3)), slots.Closed(ring, slots.Literal(4))));
        Assert.Null(Chosen([takeRing, takeString], slots.Closed(ring, slots.Literal(3)), slots.Closed(ring, slots.Literal(4))));
    }

    [Fact]
    public void ASizedArrayForAnUnsizedOneOnlyErasesItsLengthAndOwesNoProof()
    {
        var sized = slots.ArrayOf(slots.Literal(3));
        var unsized = slots.ArrayOf(Interner.GetOrCreateUnknownValue(slots.Int));
        var sizedWithObject = Function("Put", sized, clrObject);
        var unsizedWithString = Function("Put", unsized, slots.Refinements.String);

        Assert.Same(sizedWithObject, Chosen([sizedWithObject, unsizedWithString], null, sized, slots.Refinements.String));
    }
}