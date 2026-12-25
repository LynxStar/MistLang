using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class ConstructorConstraintSelectionTests
{
    private readonly HandBuiltModel built = new();

    [Theory]
    [InlineData(5L, "Byte", "Int64", "Byte")]
    [InlineData(5L, "Int64", "Byte", "Byte")]
    [InlineData(500L, "Byte", "Int64", "Int64")]
    [InlineData(null, "Byte", "Int64", "Int64")]
    public void AnIntegerConstantSelectsTheNarrowestSignatureThatHoldsIt(long? constant, string first, string second, string selected)
    {
        var integer = built.Type("Int32");
        Expression argument = constant is { } value
            ? HandBuiltModel.Literal(integer, value)
            : new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("value", integer));

        var choice = Select(argument, built.Type(first), built.Type(second));

        Assert.Same(built.Type(selected), Assert.Single(Assert.IsType<Constructor>(choice.Selected).ParametersList).Type);
    }

    [Fact]
    public void ATieIsToldApartFromNoMatch()
    {
        var left = new AbstractType("Left", "Probe", new Scope(null), null, null);
        var right = new AbstractType("Right", "Probe", new Scope(null), null, null);
        var both = HandBuiltModel.Class("Both");
        both.BaseAbstractTypes.AddRange([left, right]);

        var tie = Select(HandBuiltModel.Literal(both), left, right);
        var none = Select(HandBuiltModel.Literal(HandBuiltModel.Class("Neither")), left, right);

        Assert.Null(tie.Selected);
        Assert.Equal(2, tie.Ambiguous.Count);
        Assert.Null(none.Selected);
        Assert.Empty(none.Ambiguous);
        Assert.Equal(2, none.Unresolvable.Count);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AConstructorOverATypeParameterAnswersThatParameterAndNotAnotherOfItsName(bool sameParameter)
    {
        var box = HandBuiltModel.Class("Box<>");
        var held = DeclarationFragments.Parameter(box, box.Scope, "X");
        var constructor = new Constructor("Box", box, [new Parameter("held", held)], DeclarationFragments.Public);
        box.ConstructorsList.Add(constructor);
        var forwarded = new TypeParameter("Q", 0, new Scope(null), null);
        var closing = TypeSubstitution.ForReceiver(new ConstructedType(box, [forwarded]));

        var found = ConstructorConstraintSelection.Find(
            box, closing, [sameParameter ? forwarded : new TypeParameter("Q", 0, new Scope(null), null)], built.Interner);

        Assert.Same(sameParameter ? constructor : null, found);
    }

    [Theory]
    [InlineData(false, true, false)]
    [InlineData(true, true, true)]
    [InlineData(false, false, true)]
    public void AConstructorTakingAWritableRefDoesNotAnswerAConstraint(bool isReadonly, bool isRef, bool answers)
    {
        var box = HandBuiltModel.Class("Box<>");
        var held = DeclarationFragments.Parameter(box, box.Scope, "X");
        var constructor = new Constructor(
            "Box", box, [new Parameter("held", held, new ParameterModifier(isReadonly, isRef, OwnershipKind.Unrestricted))], DeclarationFragments.Public);
        box.ConstructorsList.Add(constructor);
        var forwarded = new TypeParameter("Q", 0, new Scope(null), null);

        var found = ConstructorConstraintSelection.Find(
            box, TypeSubstitution.ForReceiver(new ConstructedType(box, [forwarded])), [forwarded], built.Interner);

        Assert.Same(answers ? constructor : null, found);
    }

    [Fact]
    public void AValueConstructorAnswersAConstraintBesideOneTakingAWritableRef()
    {
        var made = HandBuiltModel.Class("Made");
        var integer = built.Type("Int32");
        var byValue = new Constructor("Made", made, [new Parameter("held", integer)], DeclarationFragments.Public);
        made.ConstructorsList.AddRange([
            new Constructor("Made", made, [new Parameter("held", integer, new ParameterModifier(false, true, OwnershipKind.Unrestricted))], DeclarationFragments.Public),
            byValue]);

        Assert.Same(byValue, ConstructorConstraintSelection.Find(made, TypeSubstitution.Empty, [integer], built.Interner));
    }

    private OverloadChoice<Constructor> Select(Expression argument, params IMistType[] signatures)
    {
        var parameter = new TypeParameter("T", 0, new Scope(null), null);
        parameter.ConstraintsList.AddRange(signatures.Select(signature => new ConstructorConstraint([signature])));

        return OverloadResolution.Select(ConstructorConstraintSelection.Overloads(parameter), [argument], null, null, built.Interner);
    }
}