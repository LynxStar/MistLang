using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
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

    private OverloadChoice<Constructor> Select(Expression argument, params IMistType[] signatures)
    {
        var parameter = new TypeParameter("T", 0, new Scope(null), null);
        parameter.ConstraintsList.AddRange(signatures.Select(signature => new ConstructorConstraint([signature])));

        return OverloadResolution.Select(ConstructorConstraintSelection.Overloads(parameter), [argument], null, null, built.Interner);
    }
}