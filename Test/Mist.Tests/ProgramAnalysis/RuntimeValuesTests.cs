using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltModel;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class RuntimeValuesTests
{
    private readonly HandBuiltModel model = new();
    private readonly ClassType holder = Class("Holder");
    private readonly ClassType number;

    public RuntimeValuesTests()
    {
        number = model.Type("Int32");
    }

    [Fact]
    public void CapturesParametersAndUnknownValuesHaveAnUnrefinedDomain()
    {
        var domain = Refined(number);
        var capture = new SlotCapture("n", domain, domain, Literal(number, 1L), 0);
        var parameter = new ParameterValue(new Parameter("n", domain), domain, Node());

        Assert.Same(number, RuntimeValues.RuntimeDomain(capture.Value));
        Assert.Same(number, RuntimeValues.RuntimeDomain(parameter));
        Assert.Same(number, RuntimeValues.RuntimeDomain(new UnknownValueType(domain)));
        Assert.Same(number, RuntimeValues.RuntimeDomain(new RefinementArgument(number, domain, null)));
        Assert.Null(RuntimeValues.RuntimeDomain(new LiftedType(number, 1L)));
    }

    [Fact]
    public void BareUnknownNeedsADependentNonPackSlot()
    {
        var slot = new TypeParameter("N", 0, new(null), holder) { IsDependent = true, Domain = Refined(number) };
        var pack = new TypeParameter("Ns", 1, new(null), holder) { IsDependent = true, Domain = number, PackKind = TypePackKind.Bracketed };

        Assert.Same(number, RuntimeValues.Domain(slot));
        Assert.Same(number, RuntimeValues.RuntimeDomain(UnknownType.Instance, slot));
        Assert.Null(RuntimeValues.RuntimeDomain(UnknownType.Instance, pack));
        Assert.Null(RuntimeValues.RuntimeDomain(UnknownType.Instance, new TypeParameter("T", 2, new(null), holder)));
        Assert.Null(RuntimeValues.RuntimeDomain(UnknownType.Instance));
    }

    [Fact]
    public void ABoxCanHoldAnyStorageOfTheTestedValueSlotsButMustKeepItsTypeArguments()
    {
        var item = new TypeParameter("T", 0, new(null), holder);
        var size = new TypeParameter("N", 1, new(null), holder) { IsDependent = true, Domain = number };
        holder.TypeParametersList.AddRange([item, size]);
        var exact = new ConstructedType(holder, [number, new LiftedType(number, 3L)]);
        var other = new ConstructedType(holder, [number, new LiftedType(number, 7L)]);
        var unrelated = new ConstructedType(holder, [model.Type("String"), new LiftedType(number, 3L)]);

        var storage = Assert.IsType<ConstructedType>(RuntimeValues.BoxedClosing(UnknownType.Instance, exact));

        Assert.True(RuntimeValues.CanHold(storage, exact));
        Assert.True(RuntimeValues.CanHold(exact, storage));
        Assert.False(RuntimeValues.CanHold(other, exact));
        Assert.False(RuntimeValues.CanHold(unrelated, storage));
        Assert.Null(RuntimeValues.BoxedClosing(exact, other));
    }

    [Fact]
    public void ALiteralAgainstStoredDataRequiresAnExactSlotCheck()
    {
        var slot = new TypeParameter("N", 0, new(null), holder) { IsDependent = true, Domain = number };
        holder.TypeParametersList.Add(slot);
        var input = new ConstructedType(holder, [new UnknownValueType(number)]);
        var target = new ConstructedType(holder, [new LiftedType(number, 5L)]);

        var test = Assert.Single(RuntimeValues.Tests(input, target, null)!);

        Assert.Same(slot, test.Slot);
        var interval = Assert.Single(test.Intervals);
        Assert.Equal(5, interval.Low);
        Assert.Equal(interval.Low, interval.High);
        Assert.Null(RuntimeValues.Tests(target, target, null));
    }

    [Fact]
    public void ABlankSlotDoesNotEraseALiteralCheckOnItsSibling()
    {
        var first = new TypeParameter("N", 0, new(null), holder) { IsDependent = true, Domain = number };
        var second = new TypeParameter("M", 1, new(null), holder) { IsDependent = true, Domain = number };
        holder.TypeParametersList.AddRange([first, second]);
        var input = new ConstructedType(holder, [new UnknownValueType(number), new UnknownValueType(number)]);
        var target = new ConstructedType(holder, [UnknownType.Instance, new LiftedType(number, 3L)]);

        var test = Assert.Single(RuntimeValues.Tests(input, target, null)!);

        Assert.Same(second, test.Slot);
        Assert.Equal(new SlotInterval(3, 3), Assert.Single(test.Intervals));
    }

    [Fact]
    public void TransportFollowsTheMethodDeclarationAndTheSuppliedArguments()
    {
        var method = new Method("Size", number, [], default);
        var first = new TypeParameter("M", 0, new(null), holder) { IsDependent = true, Domain = number };
        var last = new TypeParameter("N", 1, new(null), holder) { IsDependent = true, Domain = number };
        method.TypeParametersList.AddRange([first, last]);
        var value = new SlotCapture("n", number, number, Literal(number), 0).Value;
        var both = TypeSubstitution.ForMethod(method, [new UnknownValueType(number), value]);
        var one = TypeSubstitution.ForMethod(method, [new LiftedType(number, 1L), value]);

        Assert.Equal([first, last], RuntimeValues.Parameters(method, both));
        Assert.Equal([last], RuntimeValues.Parameters(method, one));
        Assert.Empty(RuntimeValues.Parameters(method, TypeSubstitution.Empty));
    }

    [Fact]
    public void AFixedContractNeedsOneDistinctClosingThatFits()
    {
        var contract = new AbstractType("Sized", "Test", null, null, null);
        var slot = new TypeParameter("N", 0, new(null), contract) { IsDependent = true, Domain = number };
        contract.TypeParametersList.Add(slot);
        var first = new ConstructedType(contract, [new LiftedType(number, 1L)]);
        var second = new ConstructedType(contract, [new LiftedType(number, 2L)]);
        var target = new ConstructedType(contract, [new UnknownValueType(number)]);
        var proofs = new SlotRefinements();

        Assert.Same(first, RuntimeValues.FixedContract(target, [first, first], proofs));
        Assert.Null(RuntimeValues.FixedContract(target, [first, second], proofs));
        Assert.Null(RuntimeValues.FixedContract(target, [], proofs));
    }

    [Fact]
    public void AClosedOrdinaryArgumentCarriesTheDependentSlotItContains()
    {
        var size = new TypeParameter("N", 0, new(null), holder) { IsDependent = true, Domain = number };
        holder.TypeParametersList.Add(size);
        var method = new Method("Blank", number, [], default);
        var parameter = new TypeParameter("T", 0, new(null), null);
        method.TypeParametersList.Add(parameter);
        var hidden = new ConstructedType(holder, [new UnknownValueType(number)]);
        var literal = new LiftedType(number, 7L);
        var written = new ConstructedType(holder, [literal]);

        Assert.Equal([size], RuntimeValues.Parameters(method, TypeSubstitution.ForMethod(method, [hidden])));
        Assert.Same(literal, RuntimeValues.CallArgument(method, [written], size));
        Assert.Same(size, Assert.Single(RuntimeValues.WitnessTests(hidden, parameter)).Witness);
        Assert.Empty(RuntimeValues.WitnessTests(hidden, hidden));
    }

    [Fact]
    public void AConstantNeedsNoInstanceValueAndBelongsOnlyToItsOwnSlot()
    {
        var slot = new TypeParameter("N", 0, new(null), holder) { IsDependent = true, Domain = number };
        holder.TypeParametersList.Add(slot);
        var literal = new LiftedType(number, 9L);
        var known = new ConstructedType(holder, [literal]);
        var unknown = new ConstructedType(holder, [UnknownType.Instance]);

        Assert.Empty(RuntimeValues.StoredSlots(holder, known));
        Assert.Same(literal, RuntimeValues.Carrier(known, slot).Literal);
        Assert.Null(RuntimeValues.Carrier(known, new TypeParameter("N", 0, new(null), Class("Other"))).Literal);
        Assert.Null(RuntimeValues.Carrier(unknown, slot).Literal);
        Assert.Equal([slot], RuntimeValues.StoredSlots(holder, unknown));
    }

    [Theory]
    [InlineData("Array<,>")]
    [InlineData("Span<,>")]
    [InlineData("ReadOnlySpan<,>")]
    public void OnlyTheSecondSlotIsAlreadyCarriedAsLength(string name)
    {
        var sequence = model.Type(name);
        var element = new TypeParameter("T", 0, new(null), sequence);
        var length = new TypeParameter("N", 1, new(null), sequence) { IsDependent = true, Domain = number };
        sequence.TypeParametersList.AddRange([element, length]);
        var type = new ConstructedType(sequence, [number, new UnknownValueType(number)]);
        var sized = new ConstructedType(sequence, [number, new LiftedType(number, 3L)]);

        Assert.True(RuntimeValues.Carrier(sized, length) is (true, null));
        Assert.True(RuntimeValues.Carrier(type, length).Length);
        Assert.False(RuntimeValues.Carrier(type, element).Length);
        Assert.False(RuntimeValues.Carrier(new ConstructedType(holder, type.TypeArguments), length).Length);
        Assert.Equal([length], RuntimeValues.StoredSlots(sequence, type));
    }

    [Fact]
    public void AnInnerCarrierKeepsTheOuterValueEvenWhenOrdinalsCoincide()
    {
        var outer = new TypeParameter("N", 0, new(null), holder) { IsDependent = true, Domain = number };
        holder.TypeParametersList.Add(outer);
        var nested = new ClassType("Inner", "Test", null, holder, null);
        var inner = new TypeParameter("M", 0, new(null), nested) { IsDependent = true, Domain = number };
        nested.TypeParametersList.Add(inner);
        var enclosing = new ConstructedType(holder, [new UnknownValueType(number)]);
        var literal = new LiftedType(number, 7L);
        var receiver = new ConstructedType(nested, [literal], enclosing);

        Assert.Equal([outer], RuntimeValues.StoredSlots(nested, receiver));
        Assert.Same(literal, RuntimeValues.ClosingArgument(receiver, inner));
        _ = Assert.IsType<UnknownValueType>(RuntimeValues.ClosingArgument(receiver, outer));
    }
}