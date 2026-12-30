using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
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
    [Trait("Tier", "1")]
    [InlineData("Int32", "Int64", "Int64")]
    [InlineData("Int64", "Int32", "Int64")]
    [InlineData("Dog", "Animal", "Animal")]
    [InlineData("unknown", "Int32", "unknown")]
    [InlineData("NonNegative", "Int32", "Int32")]
    [InlineData("Int32", "NonNegative", "Int32")]
    [InlineData("Feet", "Meters", "Meters")]
    public void DifferingBoundsFixToTheOneTheOthersAllConvertTo(string left, string right, string expected)
    {
        var h = new HandBuiltModel();
        var types = BoundTypes(h);
        var method = Pick(HandBuiltModel.Class("Api"));
        var arguments = new[] { HandBuiltModel.Literal(types[left]), HandBuiltModel.Literal(types[right]) };

        var inferred = TypeArgumentInference.Infer(method, arguments, TypeSubstitution.Empty, h.Interner, null, out var conflict);

        Assert.Same(types[expected], Assert.Single(inferred));
        Assert.Null(conflict);
    }

    [Fact]
    [Trait("Tier", "1")]
    public void RefinementsTheOthersReachOnlyThroughTheirBaseFixToOneOfThemRatherThanConflict()
    {
        var h = new HandBuiltModel();
        var types = BoundTypes(h);
        var method = Pick(HandBuiltModel.Class("Api"));
        var arguments = new[] { HandBuiltModel.Literal(types["NonNegative"]), HandBuiltModel.Literal(types["Positive"]) };

        var inferred = TypeArgumentInference.Infer(method, arguments, TypeSubstitution.Empty, h.Interner, null, out var conflict);

        Assert.Contains(Assert.IsType<RefinedType>(Assert.Single(inferred)), new[] { types["NonNegative"], types["Positive"] });
        Assert.Null(conflict);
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

    private static Dictionary<string, IMistType> BoundTypes(HandBuiltModel h)
    {
        var animal = HandBuiltModel.Class("Animal");
        var feet = HandBuiltModel.Struct("Feet");
        var meters = HandBuiltModel.Struct("Meters");
        _ = HandBuiltModel.Conversion(feet, feet, meters);

        return new()
        {
            ["Int32"] = h.Type("Int32"),
            ["Int64"] = h.Type("Int64"),
            ["unknown"] = UnknownType.Instance,
            ["Animal"] = animal,
            ["Dog"] = HandBuiltModel.Class("Dog", animal),
            ["NonNegative"] = HandBuiltModel.Refined(h.Type("Int32"), "NonNegative"),
            ["Positive"] = HandBuiltModel.Refined(h.Type("Int32"), "Positive"),
            ["Feet"] = feet,
            ["Meters"] = meters,
        };
    }
}