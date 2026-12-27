using Mist.ProgramAnalysis.Facts;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.RuntimeDependentValues;

[Trait("Tier", "1")]
public sealed class ClosingRelationDecisionTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly FlowGraphs graphs = new();
    private readonly FactReading reading;
    private readonly TypeParameter low;
    private readonly TypeParameter high;

    public ClosingRelationDecisionTests()
    {
        reading = new FactReading(graphs);
        (low, high) = Pair("P<,>", "A", "B");
        Where(low, new ComparisonPattern(HandBuiltModel.Node(), slots.Int, ComparisonKind.GreaterThanOrEqual, HandBuiltModel.Literal(slots.Int, 0L)));
        Where(high, AtLeast(low));
    }

    private (TypeParameter Low, TypeParameter High) Pair(string name, string lowName, string highName)
    {
        var pair = HandBuiltSlots.Generic(HandBuiltModel.Class(name), lowName, slots.Int);
        var second = new TypeParameter(highName, 1, pair.Scope, pair) { IsDependent = true, Domain = (MistType)slots.Int };
        pair.TypeParametersList.Add(second);
        return (pair.TypeParametersList[0], second);
    }

    private ComparisonPattern AtLeast(TypeParameter bound)
    {
        return new ComparisonPattern(HandBuiltModel.Node(), slots.Int, ComparisonKind.GreaterThanOrEqual, new TypeReferenceExpression(HandBuiltModel.Node(), bound));
    }

    private static void Where(TypeParameter parameter, Pattern predicate)
    {
        parameter.RefinementNode = HandBuiltModel.Node();
        parameter.Refinement = predicate;
    }

    private Dictionary<TypeParameter, IMistType> Closing(IMistType a, IMistType b)
    {
        return new Dictionary<TypeParameter, IMistType>(ReferenceEqualityComparer.Instance) { [low] = a, [high] = b };
    }

    private Proof? Static(IMistType a, IMistType b)
    {
        return ClosingRelations.Judge(
            FactState.Empty, reading, high, b, Closing(a, b), filled => !filled.Any(argument => argument is CapturedValue),
            (ref FactState at, TypeParameter sibling, IMistType filled) => SlotReads.Value(ref at, reading, filled, null, sibling));
    }

    private Proof? Mixed(FactState state, SlotCapture a, IMistType b)
    {
        return ClosingRelations.Judge(
            state, reading, high, b, Closing(a.Value, b), filled => filled.Any(argument => argument is CapturedValue),
            (ref FactState at, TypeParameter sibling, IMistType filled) => SlotReads.Value(ref at, reading, filled, null, sibling));
    }

    [Fact]
    public void TheRelationOfAWhereIsOnlyTheBoundsThatNameAnotherSlot()
    {
        var relation = ClosingRelations.Of(high);

        Assert.True(relation?.Values.IsEverything);
        Assert.Same(low, Assert.Single(relation!.Bounds).Named);
        Assert.Null(ClosingRelations.Of(low));
    }

    [Fact]
    public void AConstantClosingIsJudgedWithEachSlotItNamesReadAsItsConstant()
    {
        _ = Assert.IsType<Refuted>(Static(slots.Literal(0), slots.Literal(-2)));
        _ = Assert.IsType<Proven>(Static(slots.Literal(1), slots.Literal(3)));
        _ = Assert.IsType<Proven>(Static(slots.Literal(3), slots.Literal(3)));
    }

    [Fact]
    public void AForwardedClosingIsJudgedOnlyByTheForwardedParametersOwnWheres()
    {
        var (x, y) = Pair("R<,>", "X", "Y");
        Assert.True(Static(x, y) is Refuted);

        Where(x, new ComparisonPattern(HandBuiltModel.Node(), slots.Int, ComparisonKind.GreaterThanOrEqual, HandBuiltModel.Literal(slots.Int, 0L)));
        Where(y, new ComparisonPattern(HandBuiltModel.Node(), slots.Int, ComparisonKind.GreaterThanOrEqual, HandBuiltModel.Literal(slots.Int, 0L)));
        Assert.True(Static(x, y) is Refuted);

        Where(y, AtLeast(x));
        _ = Assert.IsType<Proven>(Static(x, y));
    }

    [Fact]
    public void AMixedClosingIsJudgedOverTheFactsInHandOfTheCaptureItNames()
    {
        var a = slots.Capture(new LocalVariable("a", slots.Int));
        var value = graphs.FactValues.Create(slots.Int, "a", HandBuiltModel.Node());
        var held = FactState.Empty with { Bindings = Bindings.Empty.Set(a, value), Bag = Bag.Empty.Add(Fact.In(value, IntegralSet.Of(Admitted.AtLeast(0)))) };
        var bounded = held with { Bag = held.Bag.Add(Fact.In(value, IntegralSet.Of(Admitted.AtMost(1)))) };

        _ = Assert.IsType<Refuted>(Mixed(held, a, slots.Literal(1)));
        _ = Assert.IsType<Proven>(Mixed(bounded, a, slots.Literal(1)));
        Assert.Null(Static(a.Value, slots.Literal(1)));
    }

    private (TypeParameter Capacity, TypeParameter SourceSize, MemberType Owner) OwnedMethodSlot()
    {
        var owner = HandBuiltSlots.Generic(HandBuiltModel.Class("Buffer<>"), "Capacity", slots.Int);
        var method = new Method("FromSource", slots.Int, [], new MemberModifiers());
        var sourceSize = new TypeParameter("SourceSize", 0, new Scope(owner.Scope), owner) { IsDependent = true, Domain = (MistType)slots.Int, DeclaringMethod = method };
        method.TypeParametersList.Add(sourceSize);
        Where(sourceSize, new ComparisonPattern(HandBuiltModel.Node(), slots.Int, ComparisonKind.LessThanOrEqual, new TypeReferenceExpression(HandBuiltModel.Node(), owner.TypeParametersList[0])));
        return (owner.TypeParametersList[0], sourceSize, owner);
    }

    private Proof? Owned(TypeParameter parameter, IMistType argument, IReadOnlyDictionary<TypeParameter, IMistType> closing)
    {
        return ClosingRelations.Judge(
            FactState.Empty, reading, parameter, argument, closing, filled => !filled.Any(argument => argument is CapturedValue),
            (ref FactState at, TypeParameter sibling, IMistType filled) => SlotReads.Value(ref at, reading, filled, null, sibling));
    }

    [Fact]
    public void AMethodSlotsWhereThatNamesItsOwnersSlotIsJudgedWithTheOwnersClosing()
    {
        var (capacity, sourceSize, _) = OwnedMethodSlot();
        Dictionary<TypeParameter, IMistType> call(long size, long held)
        {
            return new(ReferenceEqualityComparer.Instance) { [sourceSize] = slots.Literal(size), [capacity] = slots.Literal(held) };
        }

        _ = Assert.IsType<Refuted>(Owned(sourceSize, slots.Literal(4), call(4, 2)));
        _ = Assert.IsType<Proven>(Owned(sourceSize, slots.Literal(2), call(2, 4)));
        _ = Assert.IsType<Proven>(Owned(sourceSize, slots.Literal(4), call(4, 4)));
    }

    [Fact]
    public void ABoundNamingASlotTheClosingDoesNotFillIsRefusedRatherThanSkipped()
    {
        var (_, sourceSize, _) = OwnedMethodSlot();
        var unfilled = new Dictionary<TypeParameter, IMistType>(ReferenceEqualityComparer.Instance) { [sourceSize] = slots.Literal(0) };

        var refused = Assert.IsType<Refuted>(Owned(sourceSize, slots.Literal(0), unfilled));
        Assert.Empty(refused.FailingCase.Facts);
    }

    [Fact]
    public void ACallInsideTheOwnerReadsTheOwnersSlotAsItselfAndTheSubstitutionWinsOverIt()
    {
        var (capacity, sourceSize, owner) = OwnedMethodSlot();
        var inside = new Scope(owner.Scope);

        Where(capacity, new ComparisonPattern(HandBuiltModel.Node(), slots.Int, ComparisonKind.GreaterThanOrEqual, HandBuiltModel.Literal(slots.Int, 0L)));

        var forwarded = ClosingRelations.Site(TypeSubstitution.Empty.With(sourceSize, slots.Literal(2)), inside);
        Assert.Same(capacity, forwarded[capacity]);
        _ = Assert.IsType<Refuted>(Owned(sourceSize, slots.Literal(2), forwarded));
        _ = Assert.IsType<Proven>(Owned(sourceSize, slots.Literal(0), ClosingRelations.Site(TypeSubstitution.Empty.With(sourceSize, slots.Literal(0)), inside)));

        var closed = ClosingRelations.Site(TypeSubstitution.Empty.With(sourceSize, slots.Literal(2)).With(capacity, slots.Literal(3)), inside);
        Assert.Equal(slots.Literal(3), closed[capacity]);
        _ = Assert.IsType<Proven>(Owned(sourceSize, slots.Literal(2), closed));
        Assert.False(ClosingRelations.Site(TypeSubstitution.Empty, new Scope(null)).ContainsKey(capacity));
    }

    [Fact]
    public void ASlotClosedWithUnknownOrByACaptureOfItsOwnOwesNothingAtTheClosing()
    {
        var b = slots.Capture(new LocalVariable("b", slots.Int));

        Assert.Null(Static(UnknownType.Instance, slots.Literal(3)));
        Assert.Null(Static(slots.Literal(0), b.Value));
    }
}