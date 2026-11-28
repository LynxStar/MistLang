using Mist.ProgramAnalysis;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class FreshLeafTests
{
    private static readonly IMistType Ticket = LendingConventionTests.Type("linear struct");

    [Theory]
    [InlineData("construction")]
    [InlineData("default")]
    [InlineData("call")]
    [InlineData("clone")]
    [InlineData("selection of constructions")]
    public void AValueTheLendMakesIsFresh(string shape)
    {
        var value = Value(shape);

        Assert.NotEmpty(FreshLeaves.Of(value));
        Assert.True(FreshLeaves.All(value));
    }

    [Theory]
    [InlineData("local")]
    [InlineData("selection of a construction and a local")]
    [InlineData("replace")]
    [InlineData("ref-returning call")]
    public void AValueSomethingElseNamesIsNotFresh(string shape)
    {
        Assert.Empty(FreshLeaves.Of(Value(shape)));
    }

    private static Expression Value(string shape)
    {
        return shape switch
        {
            "construction" => New(),
            "default" => new DefaultExpression(HandBuiltModel.Node(), Ticket),
            "call" => Call(isRef: false),
            "clone" => new CloneExpression(HandBuiltModel.Node(), Local()),
            "selection of constructions" => new CoalesceExpression(HandBuiltModel.Node(), New(), New(), Ticket),
            "local" => Local(),
            "selection of a construction and a local" => new CoalesceExpression(HandBuiltModel.Node(), Local(), New(), Ticket),
            "replace" => new ReplaceExpression(HandBuiltModel.Node(), Local(), New(), Ticket),
            "ref-returning call" => Call(isRef: true),
            _ => throw new ArgumentOutOfRangeException(nameof(shape)),
        };
    }

    private static NewExpression New()
    {
        return new NewExpression(HandBuiltModel.Node(), Ticket, [], constructor: null, initializer: [], parameterTypes: null);
    }

    private static LocalReferenceExpression Local()
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("t", Ticket));
    }

    private static InvocationExpression Call(bool isRef)
    {
        var method = new Method("Make", Ticket, [], DeclarationFragments.Public with { IsStatic = true, IsRef = isRef });
        return new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), method), [], Ticket, method, []);
    }
}