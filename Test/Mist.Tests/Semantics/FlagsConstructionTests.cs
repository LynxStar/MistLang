using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.FlagsFragments;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class FlagsConstructionTests
{
    private readonly FlagsFragments f = new();
    private readonly TypeParameter parameter;

    public FlagsConstructionTests()
    {
        parameter = new TypeParameter("T", 0, f.Fragments.Types, null);
        f.Fragments.Types.DeclareTopLevelType("T", parameter);
        f.Access.Assembly = MistAssembly.Ambient;
        f.Built.Type("Array<,>").Assembly = MistAssembly.Ambient;
    }

    [Theory]
    [InlineData("empty")]
    [InlineData("one")]
    [InlineData("parenthesized")]
    [InlineData("nested")]
    [InlineData("switch")]
    [InlineData("switch with an empty arm")]
    [InlineData("switch with a member arm")]
    public void ALiteralBuildsTheCombinationTheConstraintTakes(string form)
    {
        Constrain([f.Access]);

        var creation = Built(Written(form));

        Assert.Same(f.Access, Assert.Single(creation.Arguments).Type);
        Assert.Same(f.Access, Assert.Single(creation.ParameterTypes!));
        Assert.Empty(f.Errors);
    }

    [Theory]
    [InlineData("empty")]
    [InlineData("one")]
    public void ALiteralStillReachesTheConstraintThatTakesAnArray(string form)
    {
        Constrain([f.Access], [f.Array(f.Access)]);

        _ = Assert.IsType<ArrayLiteralExpression>(Assert.Single(Built(Written(form)).Arguments));
        Assert.Empty(f.Errors);
    }

    [Theory]
    [InlineData("empty")]
    [InlineData("one")]
    public void AnOptionalConstraintTakesTheCombination(string form)
    {
        Constrain([f.Optional(f.Access)]);

        Assert.Contains(BodyParts(Built(Written(form))), part => part is FlagsLiteralExpression);
        Assert.Empty(f.Errors);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ALambdaResultAndATupleElementAreCombinations(bool tuple)
    {
        var pair = new TupleLiteralExpressionPrimaryNode
        {
            First = new UnnamedTupleLiteralElementTupleLiteralElementNode { Value = Literal(Local("read")) },
            Rest = new UnnamedTupleLiteralElementTupleLiteralElementNode { Value = Local("number") },
        };
        Constrain([tuple
            ? f.Built.Interner.GetOrCreateTupleType([f.Access, f.Integer])
            : f.Built.Interner.GetOrCreateFunctionType([f.Integer], f.Access, false)]);

        var creation = Built(tuple
            ? BindingFragments.Expression(pair)
            : new LambdaFormExpressionNode { Lambda = BindingFragments.Lambda(Literal(Local("read"))) });

        Assert.Contains(BodyParts(creation), part => part is FlagsLiteralExpression);
        Assert.Empty(f.Errors);
    }

    [Fact]
    public void TheOtherArgumentsChooseBetweenTwoConstraintsThatTakeTheEnum()
    {
        Constrain([f.Access, f.Text], [f.Access, f.Integer]);

        var creation = Built(Literal(Local("read")), Local("number"));

        Assert.Equal([f.Access, f.Integer], creation.ParameterTypes!);
        _ = Assert.IsType<FlagsLiteralExpression>(creation.Arguments[0]);
        Assert.Empty(f.Errors);
    }

    [Fact]
    public void AVoidOnlyCSharpCanPlaceStandsBesideACombination()
    {
        Constrain([f.Access, f.Optional(f.Text)], [f.Access, f.Integer]);
        var nothing = new TypeLiteralExpressionPrimaryNode { TypeRef = new TypeReferenceNode { First = new VoidSingleTypeRefSingleTypeRefNode() } };

        var creation = Built(Literal(Local("read")), BindingFragments.Expression(nothing));

        _ = Assert.IsType<FlagsLiteralExpression>(creation.Arguments[0]);
        Assert.Empty(f.Errors);
    }

    [Fact]
    public void AnEmptyLiteralForTwoFlagsEnumsIsAmbiguous()
    {
        Constrain([f.Access], [f.Share]);

        _ = Assert.IsType<ErrorExpression>(Construct(Literal()));

        Assert.Equal(["MIST0386"], f.Errors);
    }

    [Fact]
    public void AForeignElementIsLeftInTheCombinationForItsOwnError()
    {
        Constrain([f.Access]);

        var literal = Assert.IsType<FlagsLiteralExpression>(Assert.Single(Built(Literal(Local("read"), Local("shared"))).Arguments));

        Assert.Equal([f.Access, f.Share], literal.Elements.Select(element => element.Type));
    }

    [Theory]
    [InlineData("array variable", "MIST0699")]
    [InlineData("empty for an array", "MIST0375")]
    [InlineData("number for text", "MIST0699")]
    public void WhatCannotBeACombinationKeepsTheErrorOfTheFirstChoice(string form, string error)
    {
        _ = f.Fragments.Local("many", f.Array(f.Access));
        Constrain(form == "array variable" ? [f.Access] : form == "empty for an array" ? [f.Array(f.Integer)] : [f.Text]);

        _ = Construct(form switch
        {
            "array variable" => Local("many"),
            "empty for an array" => Literal(),
            _ => Literal(Local("number")),
        });

        Assert.Equal([error], f.Errors);
    }

    private static ExpressionNode Written(string form)
    {
        return form switch
        {
            "empty" => Literal(),
            "one" => Literal(Local("read")),
            "parenthesized" => Parenthesized(Literal(Local("read"))),
            "nested" => Literal(Literal(Local("read")), Local("write")),
            "switch" => Selection(Literal(Local("read")), Literal(Local("write"), Local("read"))),
            "switch with an empty arm" => Selection(Literal(Local("read")), Literal()),
            _ => Selection(Local("write"), Literal(Local("read"))),
        };
    }

    private static IEnumerable<object> BodyParts(NewExpression creation)
    {
        return creation.Arguments.SelectMany(BodyWalker.DescendantsAndSelf);
    }

    private void Constrain(params IMistType[][] signatures)
    {
        parameter.ConstraintsList.AddRange(signatures.Select(signature => new ConstructorConstraint(signature)));
    }

    private NewExpression Built(params ExpressionNode[] arguments)
    {
        return Assert.IsType<NewExpression>(Construct(arguments));
    }

    private Expression Construct(params ExpressionNode[] arguments)
    {
        var creation = BindingFragments.At<ObjectCreationExpressionPrimaryNode>(40);
        creation.Type = BindingFragments.Name("T");
        creation.Arguments = BindingFragments.Arguments(arguments);
        return f.Fragments.Bind(creation);
    }
}