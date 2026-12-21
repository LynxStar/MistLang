using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

/// <summary>
/// An optional naming its subject's own type holds every value the subject can, absence included. C# has no
/// nullable type pattern, so the test is spelled as the binding it always is.
/// </summary>
[Trait("Tier", "2")]
public sealed class OptionalSubjectPatternEmissionTests
{
    private readonly HandBuiltModel model = new();

    [Theory]
    [InlineData("Int32")]
    [InlineData("String")]
    public void AnOptionalNamingTheSubjectsOwnTypeBindsTheSubjectWhole(string inner)
    {
        var optional = model.Interner.GetOrCreateUnionType([model.Type(inner), model.Type("Void")]);
        var subject = new LocalVariable("x", optional);
        var bound = new LocalVariable("v", optional);
        var test = new IsPatternExpression(HandBuiltModel.Node(), new LocalReferenceExpression(HandBuiltModel.Node(), subject),
            new TypeTestPattern(HandBuiltModel.Node(), optional, bound), model.Type("Boolean"));

        Assert.Equal("x is var v", PropertyPatternEmissionTests.Emit(test));
    }

    [Fact]
    public void AnOptionalWithoutABindingStillMatchesAbsence()
    {
        var optional = model.Interner.GetOrCreateUnionType([model.Type("Int32"), model.Type("Void")]);
        var subject = new LocalVariable("x", optional);
        var test = new IsPatternExpression(HandBuiltModel.Node(), new LocalReferenceExpression(HandBuiltModel.Node(), subject),
            new TypeTestPattern(HandBuiltModel.Node(), optional, null), model.Type("Boolean"));

        Assert.Equal("x is var _", PropertyPatternEmissionTests.Emit(test));
    }

    [Fact]
    public void ThePresentConstituentOfAnOptionalIsStillTestedByType()
    {
        var integer = model.Type("Int32");
        var optional = model.Interner.GetOrCreateUnionType([integer, model.Type("Void")]);
        var subject = new LocalVariable("x", optional);
        var bound = new LocalVariable("v", integer);
        var test = new IsPatternExpression(HandBuiltModel.Node(), new LocalReferenceExpression(HandBuiltModel.Node(), subject),
            new TypeTestPattern(HandBuiltModel.Node(), integer, bound, integer), model.Type("Boolean"));

        Assert.DoesNotContain("var", PropertyPatternEmissionTests.Emit(test));
    }
}