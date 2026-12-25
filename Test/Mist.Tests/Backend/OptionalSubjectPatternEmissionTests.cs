using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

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

    [Theory]
    [InlineData("v", false, "(x is int __e1 && (int?)__e1 is var v)")]
    [InlineData(null, false, "x is int")]
    [InlineData(null, true, "x is not int")]
    public void AParameterClosedWithAnOptional_IsTestedAsItsPresentType(string? binding, bool negated, string expected)
    {
        var open = new TypeParameter("T", 0, new Scope(null), null);
        Pattern test = new TypeTestPattern(HandBuiltModel.Node(), open, binding is null ? null : new LocalVariable(binding, open));

        using var copy = Copy(open);

        Assert.Equal(expected, Test(open, negated ? new NegatedPattern(HandBuiltModel.Node(), open, test) : test));
    }

    [Theory]
    [InlineData("v", "x is var v")]
    [InlineData(null, "x is var _")]
    public void AnOptionalParameterClosedWithAnOptional_HoldsAPresentElementThatIsItselfAbsent(string? binding, string expected)
    {
        var open = new TypeParameter("T", 0, new Scope(null), null);
        var stored = new UnionType([open, model.Type("Void")]);
        var test = new TypeTestPattern(HandBuiltModel.Node(), open, binding is null ? null : new LocalVariable(binding, open));

        using var copy = Copy(open);

        Assert.Equal(expected, Test(stored, test));
    }

    private IDisposable Copy(TypeParameter open)
    {
        var integer = new StructType("Int32", "Standard", new Scope(null), null, null);
        return TypeNameEmitter.Substituting(TypeSubstitution.ForParameters([open], [new UnionType([integer, model.Type("Void")])]));
    }

    private string Test(IMistType subject, Pattern pattern)
    {
        BodyEmitter.ResetTemporaries();
        var scrutinee = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("x", subject));
        return PropertyPatternEmissionTests.Emit(new IsPatternExpression(HandBuiltModel.Node(), scrutinee, pattern, model.Type("Boolean")));
    }
}