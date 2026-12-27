using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class SpanConversionTests
{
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