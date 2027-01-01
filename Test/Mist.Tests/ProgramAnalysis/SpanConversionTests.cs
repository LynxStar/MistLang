using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class SpanConversionTests
{
    [Theory]
    [InlineData("Span<,>", false)]
    [InlineData("ReadOnlySpan<,>", false)]
    [InlineData("Span<,>", true)]
    [InlineData("ReadOnlySpan<,>", true)]
    public void AcceptsKnownLength(string family, bool pair)
    {
        var built = new HandBuiltModel();
        var integer = new StructType("Int32", "Standard", null, null, null);
        var span = new StructType(family, "Standard", null, null, null);
        span.TypeParametersList.Add(new TypeParameter("T", 0, span.Scope, span));
        span.TypeParametersList.Add(new TypeParameter("Length", 1, span.Scope, span) { IsDependent = true, Domain = HandBuiltModel.Refined(integer, "ZeroOrPositiveInt") });
        var definition = HandBuiltModel.Struct("Pair<>");
        definition.TypeParametersList.Add(new TypeParameter("T", 0, definition.Scope, definition));
        IMistType element = pair ? new ConstructedType(definition, [integer]) : integer;
        var source = new ConstructedType(span, [element, new LiftedType(integer, 2L)]);
        var target = new ConstructedType(span, [element, UnknownType.Instance]);

        Assert.Null(Assignability.Judge(source, target, built.Interner));
    }

    [Fact]
    public void ErasingLengthPreservesTheElementAndCannotGrantWriteAccess()
    {
        var model = new HandBuiltModel();
        var integer = model.Type("Int32");
        var length = new UnknownValueType(integer);
        var sized = new ConstructedType(model.Type("Span<,>"), [integer, new LiftedType(integer, 3L)]);
        var view = new ConstructedType(model.Type("Span<,>"), [integer, length]);
        var readOnly = new ConstructedType(model.Type("ReadOnlySpan<,>"), [integer, length]);
        var other = new ConstructedType(model.Type("Span<,>"), [model.Type("Byte"), length]);

        Assert.Equal(ValueConversion.Retype, ValueConversions.Direct(sized, view));
        Assert.Equal(ValueConversion.Widen, ValueConversions.Direct(sized, readOnly));
        Assert.Null(ValueConversions.Direct(readOnly, view));
        Assert.Null(ValueConversions.Direct(sized, other));
    }
}