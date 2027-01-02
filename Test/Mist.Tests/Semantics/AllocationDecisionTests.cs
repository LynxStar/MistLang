using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

public sealed class AllocationDecisionTests
{
    [Theory]
    [Trait("Tier", "1")]
    [InlineData(null, null)]
    [InlineData(-1, null)]
    [InlineData(0, 0)]
    [InlineData(int.MaxValue, int.MaxValue)]
    [InlineData(2147483648L, null)]
    [InlineData(ulong.MaxValue, null)]
    public void OnlyNonnegativeInt32LiteralsGiveStaticLengths(object? integral, int? expected)
    {
        decimal? value = integral is null ? null : Convert.ToDecimal(integral);

        Assert.Equal(expected, AllocationBinding.WrittenLength(value));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(null, false)]
    [InlineData("Other.ReadOnlySpan<,>", false)]
    [InlineData("Standard.ReadOnlySpan<,>", true)]
    public void OnlyTheReadOnlyDefinitionSelectsReadOnlyStorage(string? definition, bool readOnly)
    {
        var family = AllocationBinding.StackFamily(definition, "Standard.ReadOnlySpan<,>");

        Assert.Equal(readOnly ? AllocationFamily.ReadOnlySpan : AllocationFamily.Span, family);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void FailedElementPrecedesFailedSizeAndNeitherProducesACapture()
    {
        var f = new AllocationBindingFragments().Binding;
        var node = ParsedSyntax.Postfix("new Missing[absent]").Target;

        var array = Assert.IsType<ArrayCreationExpression>(ExpressionBinder.BindPrimary(node, f.Binding, f.Builder));

        Assert.Same(node, array.Node);
        Assert.True(array.ElementTypeIsFailed);
        Assert.Same(ErrorType.Instance, array.ElementType);
        Assert.Empty(array.Captures);
        _ = Assert.IsType<UnknownValueType>(Assert.IsType<ConstructedType>(array.Type).TypeArguments[1]);
        Assert.Collection(f.Diagnostics.ToImmutableArray(),
            first => Assert.Contains("Missing", first.Message),
            second => Assert.Contains("absent", second.Message));
    }
}