using Mist.Generated;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class StructCopyDecisionTests
{
    [Theory]
    [InlineData("mixed")]
    [InlineData("nested")]
    [InlineData("nested-tuple")]
    [InlineData("tuple")]
    [InlineData("optional")]
    [InlineData("generic")]
    [InlineData("generic-nested")]
    [InlineData("private-readonly")]
    public void ACopyIntoAnOwnedPlaceClonesTheOwnedSlotsAndSharesTheUnchangeableOnes(string shape)
    {
        var (type, clones) = Mixed(shape);
        var source = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("m", type));

        var copy = OwnedProvenance.At(clones, OwnershipKind.Owned, source);

        Assert.Same(source, Assert.IsType<CloneExpression>(copy).Source);
        var plan = OwnedStructCopies.Of(type, clones);
        Assert.True(plan.Required);
        Assert.Null(plan.Refusal);
        Assert.DoesNotContain(plan.Slots, slot => slot.Storage.Name == "Plain");
    }

    [Fact]
    public void AFrozenLendPassesTheStructByValue()
    {
        var (type, clones) = Mixed("mixed");
        var source = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("m", type));

        Assert.Same(source, OwnedProvenance.At(clones, OwnershipKind.Frozen, source));
    }

    [Theory]
    [InlineData("local")]
    [InlineData("owned local")]
    public void AnObjectBorrowOfAStructPassesAClone(string held)
    {
        var (type, clones) = Mixed("mixed");
        var source = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("m", type) { Ownership = held == "owned local" ? OwnershipKind.Owned : OwnershipKind.Unrestricted });

        var lent = Assert.Single(OwnedProvenance.AtParameters(clones, [source], [LendingConventionTests.Declared(type, "borrowed")], callee: null));

        var clone = Assert.IsType<CloneExpression>(lent);
        Assert.True(clone.CopiesOwnedFields);
        Assert.Same(source, clone.Source);
    }

    [Theory]
    [InlineData("frozen")]
    [InlineData("readonly ref")]
    public void OnlyAnObjectBorrowClonesTheStruct(string tier)
    {
        var (type, clones) = Mixed("mixed");
        var source = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("m", type));

        Assert.Same(source, Assert.Single(OwnedProvenance.AtParameters(clones, [source], [LendingConventionTests.Declared(type, tier)], callee: null)));
    }

    [Fact]
    public void AStructMadeForTheLendIsNotClonedAgain()
    {
        var (type, clones) = Mixed("mixed");
        var made = new NewExpression(HandBuiltModel.Node(), type, [], constructor: null, initializer: [], parameterTypes: null);

        Assert.Same(made, Assert.Single(OwnedProvenance.AtParameters(clones, [made], [LendingConventionTests.Declared(type, "borrowed")], callee: null)));
    }

    [Theory]
    [InlineData("borrowed", true)]
    [InlineData("frozen", false)]
    public void AnOperandOfAnOperatorBorrowingAStructIsAClone(string tier, bool cloned)
    {
        var (type, clones) = Mixed("mixed");
        var source = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("m", type));

        var lent = Assert.Single(OwnedProvenance.Lent(clones, [source], [LendingConventionTests.Declared(type, tier)]));

        Assert.Equal(cloned, lent is CloneExpression { CopiesOwnedFields: true });
    }

    [Fact]
    public void ALinearStructIsLentByItsLocationNeverCopied()
    {
        var ticket = LendingConventionTests.Type("linear struct");
        var source = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("t", ticket));

        Assert.Same(source, Assert.Single(OwnedProvenance.AtParameters(new CloneDerivation([]), [source], [LendingConventionTests.Declared(ticket, "borrowed")], callee: null)));
    }

    [Fact]
    public void AnOwnedSourceMovesWithoutAClone()
    {
        var (type, clones) = Mixed("mixed");
        var source = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("m", type) { Ownership = OwnershipKind.Owned });

        Assert.Same(source, OwnedProvenance.At(clones, OwnershipKind.Owned, source));
    }

    [Fact]
    public void AnOwnedSlotWhoseTypeCannotBeClonedCarriesItsRefusal()
    {
        var (type, clones) = Unclonable();

        var plan = OwnedStructCopies.Of(type, clones);

        var field = Assert.Single(plan.Slots);
        Assert.Equal("V", field.Storage.Name);
        Assert.Equal(OwnedCopyKind.Clone, field.Copy.Kind);
        Assert.Contains("holds 'T', which cannot be cloned", plan.Refusal!.Why);
    }

    internal static (IMistType Type, CloneDerivation Clones) Mixed(string shape)
    {
        var scope = new Scope(null);
        var style = new ClassType("Style", "Probe", scope, null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>());
        style.Modifiers = style.Modifiers with { IsOwned = true };
        var integer = new StructType("Int32", "Standard", scope, null, null);
        Hold(style, "Size", integer);
        var mixed = OwnedStruct("Mixed", scope);
        Hold(mixed, "Plain", integer);
        if(shape != "plain")
        {
            IMistType owned = style;
            if(shape == "tuple")
            {
                owned = new TupleType([style, integer]);
            }
            else if(shape == "optional")
            {
                owned = new UnionType([style, new StructType("Void", "Standard", scope, null, null)]);
            }
            else if(shape == "generic")
            {
                owned = OwnedParameter(mixed, scope);
            }

            mixed.FieldsList.Add(new Field("Own", owned, OwnershipKind.Owned, DeclarationFragments.Public with { IsReadonly = shape == "private-readonly", Accessibility = shape == "private-readonly" ? Accessibility.Private : Accessibility.Public }) { DeclaringType = mixed });
        }

        IMistType result = mixed;
        if(shape is "nested" or "nested-tuple")
        {
            var wrapper = OwnedStruct("Wrapper", scope);
            Hold(wrapper, "Inner", shape == "nested-tuple" ? new TupleType([mixed, integer]) : mixed);
            result = wrapper;
        }
        else if(shape == "generic")
        {
            result = new ConstructedType(mixed, [style]);
        }
        else if(shape == "generic-nested")
        {
            var wrapper = OwnedStruct("Wrapper<>", scope);
            Hold(wrapper, "Inner", OwnedParameter(wrapper, scope));
            Hold(wrapper, "Plain", integer);
            result = new ConstructedType(wrapper, [mixed]);
        }

        return (result, new CloneDerivation([style, mixed]));
    }

    internal static (IMistType Type, CloneDerivation Clones) Unclonable()
    {
        var scope = new Scope(null);
        var slot = OwnedStruct("Slot", scope);
        slot.FieldsList.Add(new Field("V", OwnedParameter(slot, scope), OwnershipKind.Owned, DeclarationFragments.Public) { DeclaringType = slot });
        Hold(slot, "N", new StructType("Int32", "Standard", scope, null, null));

        return (new ConstructedType(slot, [slot.TypeParametersList[0]]), new CloneDerivation([slot]));
    }

    private static StructType OwnedStruct(string name, Scope scope)
    {
        var owned = new StructType(name, "Probe", scope, null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>());
        owned.Modifiers = owned.Modifiers with { IsOwned = true };
        return owned;
    }

    private static TypeParameter OwnedParameter(ConcreteType declaring, Scope scope)
    {
        var parameter = DeclarationFragments.Parameter(declaring, scope, "T");
        parameter.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Owned));
        return parameter;
    }

    private static void Hold(ConcreteType type, string name, IMistType held)
    {
        type.FieldsList.Add(new Field(name, held, OwnershipKind.Unrestricted, DeclarationFragments.Public) { DeclaringType = type });
    }
}