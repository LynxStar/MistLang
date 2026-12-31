using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class StackallocLengthInferenceTests
{
    private readonly AllocationBindingFragments fragments = new();

    [Theory]
    [InlineData("var", "Standard.Span<,>")]
    [InlineData("Standard.ReadOnlySpan<int, unknown>", "Standard.ReadOnlySpan<,>")]
    public void ComputedSizesRetainTheirInvocationAndCloseTheLength(string target, string family)
    {
        var allocation = Allocate($"{target} actual = stackalloc int[Size()];");
        var result = Assert.IsType<ConstructedType>(allocation.Type);
        var length = Assert.IsType<CapturedValue>(result.TypeArguments[1]);
        var invocation = Assert.IsType<InvocationExpression>(allocation.Size);

        Assert.Equal(family, result.Definition.FullyQualifiedName);
        Assert.Same(fragments.Integer, length.Domain);
        Assert.Same(invocation, Assert.Single(allocation.Captures).Initializer);
        Assert.Same(fragments.Size, invocation.Method);
        Assert.Empty(invocation.Arguments);
    }

    [Theory]
    [InlineData("-1")]
    [InlineData("2147483648")]
    public void NegativeAndOversizedLengthsCloseTheLengthAsValuesRatherThanTruncating(string size)
    {
        var allocation = Allocate($"var actual = stackalloc int[{size}];");
        var result = Assert.IsType<ConstructedType>(allocation.Type);
        var length = Assert.IsType<CapturedValue>(result.TypeArguments[1]);

        Assert.Same(fragments.Integer, length.Domain);
        Assert.Same(allocation.Size, length.Capture.Initializer);
    }

    private StackallocExpression Allocate(string statement)
    {
        var local = Assert.IsType<LocalDeclarationStatement>(fragments.Binding.BindStatement(statement));

        Assert.Empty(fragments.Binding.Errors());
        return Assert.IsType<StackallocExpression>(local.Initializer);
    }
}