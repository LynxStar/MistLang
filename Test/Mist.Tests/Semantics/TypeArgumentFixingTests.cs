using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.CallFragments;

namespace Mist.Tests.Semantics;

public sealed class TypeArgumentFixingTests
{
    private const string ConflictId = "MIST0392";
    private const string NotInferredId = "MIST0391";

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("Api.Pick(1, 2L)", "long")]
    [InlineData("Api.Pick(2L, 1)", "long")]
    [InlineData("Api.Pick(new Dog(), new Animal())", "Animal")]
    [InlineData("Api.Pick(u, 1)", "unknown")]
    [InlineData("Api.Pick(n, 4)", "int")]
    [InlineData("Api.Pick(4, n)", "int")]
    [InlineData("Api.Pick(new Feet(3), new Meters(1))", "Meters")]
    public void DifferingBoundsFixToTheOneTheOthersAllConvertTo(string text, string expected)
    {
        var f = new CallFragments();
        _ = Pick(f.Class("Api"));
        var animal = f.Class("Animal");
        _ = f.Class("Dog", animal);
        f.Local("u", UnknownType.Instance);
        f.Local("n", HandBuiltModel.Refined(f.Int, "NonNegative"));
        var feet = HandBuiltModel.Struct("Feet");
        var meters = HandBuiltModel.Struct("Meters");
        _ = Constructor(feet, f.Int);
        _ = Constructor(meters, f.Int);
        _ = HandBuiltModel.Conversion(feet, feet, meters);
        f.Fragment.Register(feet);
        f.Fragment.Register(meters);

        var call = Assert.IsType<InvocationExpression>(f.BindPostfix(text));

        Assert.Equal(expected, TypeDisplay.Mist(call.Type));
        Assert.Empty(f.Errors(ConflictId));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void RefinementsTheOthersReachOnlyThroughTheirBaseFixToOneOfThemRatherThanConflict()
    {
        var f = new CallFragments();
        _ = Pick(f.Class("Api"));
        var nonNegative = HandBuiltModel.Refined(f.Int, "NonNegative");
        var positive = HandBuiltModel.Refined(f.Int, "Positive");
        f.Local("n", nonNegative);
        f.Local("p", positive);

        var call = Assert.IsType<InvocationExpression>(f.BindPostfix("Api.Pick(n, p)"));

        Assert.Contains(Assert.IsType<RefinedType>(call.Type), new[] { nonNegative, positive });
        Assert.Empty(f.Errors(ConflictId));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("Api.Pick(\"x\", 1)", "'string', 'int'")]
    [InlineData("Api.Pick(new Dog(), new Cat())", "'Dog', 'Cat'")]
    public void BoundsNoneOfWhichTheOthersConvertToAreRefusedNamingThem(string text, string named)
    {
        var f = new CallFragments();
        _ = Pick(f.Class("Api"));
        var animal = f.Class("Animal");
        _ = f.Class("Dog", animal);
        _ = f.Class("Cat", animal);

        _ = f.BindPostfix(text);

        var conflict = Assert.Single(f.Errors(ConflictId));
        Assert.Contains(named, conflict.Message);
        Assert.Empty(f.Errors(NotInferredId));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AUnionTheCallStatesBindsWhereInferenceWouldRefuse()
    {
        var f = new CallFragments();
        _ = Pick(f.Class("Api"));

        var call = Assert.IsType<InvocationExpression>(f.BindPostfix("Api.Pick<string | int>(\"x\", 1)"));

        Assert.Equal("int | string", TypeDisplay.Mist(call.Type));
        Assert.Empty(f.Errors(ConflictId));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AConflictingCandidateIsPassedOverForOneThatApplies()
    {
        var f = new CallFragments();
        var owner = f.Class("Over");
        _ = Pick(owner);
        var fallback = Method(owner, "Pick", f.String, true, UnknownType.Instance, UnknownType.Instance);

        var call = Assert.IsType<InvocationExpression>(f.BindPostfix("Over.Pick(\"x\", 1)"));

        Assert.Same(fallback, call.Method);
        Assert.Empty(f.Errors(ConflictId));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AParameterNoArgumentMentionsIsReportedAheadOfAConflict()
    {
        var f = new CallFragments();
        _ = Generic(f.Class("Api"), "Unstated", true, ["T", "U"], _ => f.Void, p => [p[0], p[0]]);

        f.BindStatements("Api.Unstated(\"x\", 1);");

        _ = Assert.Single(f.Errors(NotInferredId));
        Assert.Empty(f.Errors(ConflictId));
    }

    private static Method Pick(ClassType owner)
    {
        return Generic(owner, "Pick", true, ["T"], p => p[0], p => [p[0], p[0]]);
    }
}