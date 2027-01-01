using Mist.Common.Source;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class MovingTypePatternBindingTests
{
    private const string Path = "Probe/Moving.mist";

    [Theory]
    [InlineData("is")]
    [InlineData("switch")]
    public void AnOwnedTypePatternMovesItsScrutineeIntoTheVariable(string form)
    {
        var f = Fixture();

        var test = Assert.IsType<TypeTestPattern>(PatternOf(Bind(f, form, "owned String s"), form));

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        Assert.True(test.MovesScrutinee);
        Assert.Equal("s", test.Binding?.Name);
        Assert.Equal(OwnershipKind.Owned, test.Binding!.Ownership);
        Assert.Same(f.Built.Type("String"), test.NarrowedType);
    }

    [Theory]
    [InlineData("is")]
    [InlineData("switch")]
    public void APlainTypePatternLeavesItsScrutineeInPlace(string form)
    {
        var f = Fixture();
        const string plain = "String s";

        var test = Assert.IsType<TypeTestPattern>(PatternOf(Bind(f, form, plain), form));

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        Assert.False(test.MovesScrutinee);
        Assert.Equal("s", test.Binding?.Name);
        Assert.Equal(OwnershipKind.Unrestricted, test.Binding!.Ownership);
    }

    [Theory]
    [InlineData("is", null)]
    [InlineData("is", "_")]
    [InlineData("switch", null)]
    [InlineData("switch", "_")]
    public void AnOwnedTypePatternWithNoVariableIsRefusedOnceAtThePattern(string form, string? name)
    {
        var f = Fixture();
        var moving = name is null ? "owned String" : $"owned String {name}";

        var test = Assert.IsType<TypeTestPattern>(PatternOf(Bind(f, form, moving), form));

        var diagnostic = Assert.Single(f.Diagnostics.ToImmutableArray());
        Assert.Equal("MIST0512", diagnostic.Number.Value);
        var start = form == "is" ? 6 : 12;
        Assert.Equal(new LinePositionSpan(new LinePosition(1, start), new LinePosition(1, start + moving.Length)), diagnostic.Position());
        Assert.Null(test.Binding);
        Assert.True(test.IsFailed);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ANamedTuplePatternMovesItsScrutineeOnlyWhenOwnedAndOwnsTheWholeOnlyThen(bool owned)
    {
        var f = Fixture();
        const string tupleType = "(Int32 a, String b) t";
        var primary = owned ? $"owned {tupleType}" : tupleType;

        var tuple = Assert.IsType<TuplePattern>(PatternOf(Bind(f, "is", primary), "is"));

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        Assert.Equal(owned, tuple.MovesScrutinee);
        Assert.Equal(["a", "b"], tuple.Elements.Select(element => element.Binding?.Name));
        Assert.Equal("t", tuple.Binding?.Name);
        Assert.Equal(owned ? OwnershipKind.Owned : OwnershipKind.Unrestricted, tuple.Binding!.Ownership);
        Assert.All(tuple.Elements, element => Assert.Equal(OwnershipKind.Unrestricted, element.Binding!.Ownership));
    }

    private static BindingFragments Fixture()
    {
        var f = new BindingFragments();
        _ = f.Local("v", f.Built.Type("Object"));
        return f;
    }

    private static Pattern PatternOf(Expression bound, string form)
    {
        return form == "is"
            ? Assert.IsType<IsPatternExpression>(bound).Pattern
            : Assert.IsType<SwitchExpression>(bound).Arms[0].Pattern;
    }

    private static Expression Bind(BindingFragments f, string form, string pattern)
    {
        if(form == "switch")
        {
            var syntax = ParsedSyntax.Parse($"v switch {{ {pattern} => v }}", MistParser.WithPositions.ParsePostfix, Path);
            return f.Bind(syntax.Target, [.. syntax.Suffix]);
        }

        var expression = ParsedSyntax.Parse($"v is {pattern}", MistParser.WithPositions.ParseExpression, Path);
        return ExpressionBinder.BindExpression(expression, f.Binding, f.Builder);
    }
}