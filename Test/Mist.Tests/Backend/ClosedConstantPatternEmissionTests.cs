using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

/// <summary>
/// A constant over T matches only a value of its own type, in a body one C# generic serves and in a copy that closes T
/// alike. C# converts the constant to the closed type or refuses it, so the copy asks the boxed value.
/// </summary>
[Trait("Tier", "2")]
public sealed class ClosedConstantPatternEmissionTests
{
    private readonly HandBuiltModel model = new();
    private readonly TypeParameter open = new("T", 0, new Scope(null), null);

    [Theory]
    [InlineData(null, "value is 1")]
    [InlineData("Int32", "value is 1")]
    [InlineData("Int64", "(value is var __e1 && ((object)__e1 is 1))")]
    [InlineData("String", "(value is var __e1 && ((object)__e1 is 1))")]
    public void AConstantOfAnotherTypeThanTheClosing_AsksTheBoxedValue(string? closing, string expected)
    {
        using var copy = closing is null ? null : Copy(model.Type(closing));

        Assert.Equal(expected, Is(Constant(1)));
    }

    [Fact]
    public void AComparisonOrANegationOfOne_AsksTheBoxedValue()
    {
        using var copy = Copy(model.Type("Int64"));

        Assert.Equal("(value is var __e1 && ((object)__e1 is > 1))", Is(Constant(1, ComparisonKind.GreaterThan)));
        Assert.Equal("(value is var __e1 && !(((object)__e1 is 1)))", Is(new NegatedPattern(HandBuiltModel.Node(), open, Constant(1))));
    }

    [Theory]
    [InlineData("Int32", "value is 1")]
    [InlineData("Int64", "(value is var __e1 && ((object)__e1 is 1))")]
    public void AnOptionalOfTheParameter_IsReadByItsPresentType(string closing, string expected)
    {
        using var copy = Copy(model.Type(closing));

        Assert.Equal(expected, Is(Constant(1, input: new UnionType([open, model.Type("Void")]))));
    }

    [Fact]
    public void AConstantAfterATestOfAWrittenType_IsComparedAsThatType()
    {
        using var copy = Copy(model.Type("Int64"));
        var tested = new TypeTestPattern(HandBuiltModel.Node(), model.Type("Int64"), null);

        Assert.Equal("value is long and 1", Is(new ConjunctionPattern(HandBuiltModel.Node(), open, [tested, Constant(1)])));
    }

    private IDisposable Copy(IMistType closing)
    {
        return TypeNameEmitter.Substituting(TypeSubstitution.ForParameters([open], [closing]));
    }

    private ComparisonPattern Constant(object value, ComparisonKind kind = ComparisonKind.Equal, IMistType? input = null)
    {
        return new ComparisonPattern(HandBuiltModel.Node(), input ?? open, kind, HandBuiltModel.Literal(model.Type(value is int ? "Int32" : "Boolean"), value));
    }

    private string Is(Pattern pattern)
    {
        BodyEmitter.ResetTemporaries();
        var diagnostics = new DiagnosticBag();
        var value = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("value", pattern.NarrowedType));
        var emitted = BodyEmitter.Render(new IsPatternExpression(HandBuiltModel.Node(), value, pattern, model.Type("Boolean")), diagnostics);
        Assert.Empty(diagnostics.ToImmutableArray());
        return emitted;
    }
}