// Asserted on the model because output cannot tell an element from a sub-sequence: a slice mistyped as
// its element type still emits `numbers[1..3]`, which Roslyn resolves to the right thing on its own.

using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class RangeAndIndexResolutionTests
{
    private readonly BindingFragments f = new();

    public RangeAndIndexResolutionTests()
    {
        f.Register(f.Built.Type("Range"));
        var array = PatternBindingTypes.IntegerArray(f);
        _ = f.Local("numbers", array);
        _ = f.Local("word", f.Built.Type("String"));
        _ = f.Local("g", HandBuiltModel.Class("Greeter"));
    }

    [Fact]
    public void AFromEndIndexIsAnIndex_NotTheIntegerItWraps()
    {
        var fromEnd = BindExpression<UnaryExpression>("^1");

        Assert.Equal(UnaryOperatorKind.FromEnd, fromEnd.OperatorKind);
        Assert.Equal("Standard.Index", fromEnd.Type.FullyQualifiedName);
        Assert.Equal("Standard.Int32", fromEnd.Operand.Type.FullyQualifiedName);
    }

    [Fact]
    public void ARangeIsARange()
    {
        var range = BindExpression<RangeExpression>("1..3");

        Assert.Equal("Standard.Range", range.Type.FullyQualifiedName);
        Assert.NotNull(range.Start);
        Assert.NotNull(range.End);
    }

    /// <summary>
    /// An omitted bound is null rather than a substituted edge value, because C# spells it by writing
    /// nothing and the two are different code. All four forms are asserted together so a change that
    /// collapses one into another cannot pass by satisfying the others.
    /// </summary>
    [Fact]
    public void EachBoundIsIndependentlyOmittable()
    {
        Assert.Equal((true, true), Bounds("1..3"));
        Assert.Equal((false, true), Bounds("..3"));
        Assert.Equal((true, false), Bounds("1.."));
        Assert.Equal((false, false), Bounds(".."));
    }

    [Fact]
    public void AFromEndBoundNestsInsideARange()
    {
        var range = BindExpression<RangeExpression>("1..^1");

        var end = Assert.IsType<UnaryExpression>(range.End);
        Assert.Equal(UnaryOperatorKind.FromEnd, end.OperatorKind);
        Assert.Equal("Standard.Index", end.Type.FullyQualifiedName);
    }

    [Fact]
    public void IndexingAnArrayYieldsItsElement()
    {
        Assert.Equal("Standard.Int32", ElementAccess("numbers[0]").Type.FullyQualifiedName);
        Assert.Equal("Standard.Int32", ElementAccess("numbers[^1]").Type.FullyQualifiedName);
    }

    [Fact]
    public void SlicingAnArrayYieldsAnArray_NotItsElement()
    {
        var sliced = ElementAccess("numbers[1..3]");
        var constructed = Assert.IsType<ConstructedType>(sliced.Type);

        Assert.Equal("Standard.Array<,>", constructed.Definition.FullyQualifiedName);
        Assert.Equal("Standard.Int32", constructed.TypeArguments[0].FullyQualifiedName);
    }

    [Fact]
    public void SlicingASlicedArrayStillYieldsAnIndexableArray()
    {
        var sliced = ElementAccess("numbers[1..3][^1]");

        Assert.Equal("Standard.Int32", sliced.Type.FullyQualifiedName);
    }

    [Fact]
    public void SlicingAStringYieldsAString()
    {
        var sliced = ElementAccess("word[1..3]");

        Assert.Equal("Standard.String", sliced.Type.FullyQualifiedName);
    }

    [Fact]
    public void SlicingAReceiverThatYieldsNoSubsequenceIsRefused()
    {
        _ = f.BindPostfix("g[1..2]");

        _ = Assert.Single(f.Errors("MIST0353"));
    }

    private (bool HasStart, bool HasEnd) Bounds(string statement)
    {
        var range = BindExpression<RangeExpression>(statement);
        return (range.Start is not null, range.End is not null);
    }

    private IndexExpression ElementAccess(string text)
    {
        return Assert.IsType<IndexExpression>(f.BindPostfix(text));
    }

    private T BindExpression<T>(string text) where T : Expression
    {
        return Assert.IsType<T>(ExpressionBinder.BindExpression(ParsedSyntax.Expression(text), f.Binding, f.Builder));
    }
}