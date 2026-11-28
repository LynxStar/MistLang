using Mist.ProgramAnalysis;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class LentLocationDecisionTests
{
    private static readonly IMistType Ticket = LendingConventionTests.Type("linear struct");

    private static readonly Parameter Lent = LendingConventionTests.Declared(Ticket, "borrowed");

    [Theory]
    [InlineData("operator", "an operator or a conversion cannot take a parameter by reference")]
    [InlineData("conversion", "an operator or a conversion cannot take a parameter by reference")]
    [InlineData("indexer", "an indexer cannot take a parameter by reference")]
    [InlineData("method", null)]
    public void ADeclarationWhereCSharpTakesNoRefCannotLendByLocation(string owner, string? expected)
    {
        object declaring = owner switch
        {
            "operator" => new Operator(OperatorKind.EqualEqual, Ticket, [Lent], DeclarationFragments.Public with { IsStatic = true }),
            "conversion" => new CastOperator(Ticket, Lent, isImplicit: true, DeclarationFragments.Public with { IsStatic = true }),
            "indexer" => new Indexer(Ticket, [Lent], DeclarationFragments.Public),
            _ => new Method("Punch", Ticket, [Lent], DeclarationFragments.Public),
        };

        Assert.Equal(expected, LentLocationDecision.Declared(Lent, declaring));
    }

    [Theory]
    [InlineData("optional linear struct", true)]
    [InlineData("optional owned struct", false)]
    public void ABorrowedOptionalOfALinearStructCannotLendWhatItHolds(string type, bool refused)
    {
        var parameter = LendingConventionTests.Declared(LendingConventionTests.Type(type), "borrowed");

        Assert.Equal(refused, LentLocationDecision.Declared(parameter, new Method("Look", Ticket, [parameter], DeclarationFragments.Public)) is not null);
    }

    [Theory]
    [InlineData("local", false, null)]
    [InlineData("construction", false, null)]
    [InlineData("construction", true, "a constructor chain or a collection initializer cannot hold a value made for the lend")]
    [InlineData("selection", false, "a computed value is not a storage location")]
    [InlineData("class this", false, "'this' of a class is not a storage location the backend can lend")]
    [InlineData("converted local", false, "its declared type is not the parameter's")]
    public void AnArgumentLentByLocationIsAStorageLocationOrAValueMadeForTheLend(string shape, bool chained, string? expected)
    {
        var parameter = shape == "class this" ? LendingConventionTests.Declared(LendingConventionTests.Type("linear type parameter"), "borrowed") : Lent;

        Assert.Equal(expected, LentLocationDecision.Argument(Argument(shape), parameter, closed: null, chained));
    }

    [Fact]
    public void AnArgumentForAnyOtherParameterIsNotJudged()
    {
        Assert.Null(LentLocationDecision.Argument(Argument("selection"), LendingConventionTests.Declared(Ticket, "frozen"), closed: null, chained: false));
    }

    [Theory]
    [InlineData("local", true)]
    [InlineData("construction", false)]
    public void AssigningAByLocationParameterAnotherValueWouldOverwriteTheCallersValue(string value, bool refused)
    {
        var target = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("t", Ticket) { Parameter = Lent });

        Assert.Equal(refused, LentLocationDecision.Assigned(target, Argument(value)) is not null);
    }

    [Theory]
    [InlineData("borrowed", true)]
    [InlineData("borrowed ref", true)]
    [InlineData("frozen", false)]
    public void AnAsyncMemberCannotTakeALocation(string tier, bool refused)
    {
        Assert.Equal(refused, LentLocationDecision.Asynchronous(LendingConventionTests.Declared(Ticket, tier)) is not null);
    }

    [Theory]
    [InlineData("construction", true, true)]
    [InlineData("construction", false, false)]
    [InlineData("local", true, false)]
    public void AValueMadeForALendByLocationCannotBeHeldWhileALaterArgumentAwaits(string first, bool awaits, bool refused)
    {
        var count = new Method("Count", Ticket, [], DeclarationFragments.Public with { IsStatic = true, IsAsync = awaits });
        var later = new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), count), [], Ticket, count, []);
        var frozen = LendingConventionTests.Declared(Ticket, "frozen");

        Assert.Equal(refused, LentLocationDecision.Awaited([Argument(first), later], [Lent, frozen], 0) is not null);
    }

    private static Expression Argument(string shape)
    {
        var local = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("t", Ticket));
        var made = new NewExpression(HandBuiltModel.Node(), Ticket, [], constructor: null, initializer: [], parameterTypes: null);
        return shape switch
        {
            "local" => local,
            "construction" => made,
            "selection" => new CoalesceExpression(HandBuiltModel.Node(), local, made, Ticket),
            "class this" => new ThisExpression(HandBuiltModel.Node(), HandBuiltModel.OwnedClass("Seal")),
            "converted local" => new ImplicitConversionExpression(HandBuiltModel.Node(), local, HandBuiltModel.Refined(Ticket), []),
            _ => throw new ArgumentOutOfRangeException(nameof(shape)),
        };
    }
}