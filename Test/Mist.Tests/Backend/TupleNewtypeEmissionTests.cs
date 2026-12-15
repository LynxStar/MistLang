using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class TupleNewtypeEmissionTests
{
    [Fact]
    public void EmitsNominalStorageAndBothCopyDirections()
    {
        var shapes = new GenericDefaultShapes();
        var type = new TupleNewtype("Row", "Probe", null, null);
        var tuple = new TupleType([shapes.Integer, shapes.Integer]);
        type.Shape = tuple;
        type.CloneSourceType = tuple;
        _ = HandBuiltModel.Conversion(type, type, tuple);
        _ = HandBuiltModel.Conversion(type, tuple, type, isImplicit: false);

        var writer = new CSharpWriter();
        TupleNewtypeEmitter.Emit(type, writer);
        var text = writer.ToString();

        Assert.Contains("public struct Row", text, StringComparison.Ordinal);
        Assert.Contains("public int Item1;", text, StringComparison.Ordinal);
        Assert.Contains("public int Item2;", text, StringComparison.Ordinal);
        Assert.Contains("explicit operator Row((int, int) value) => new Row(value.Item1, value.Item2);", text, StringComparison.Ordinal);
        Assert.Contains("implicit operator (int, int)(Row value) => (value.Item1, value.Item2);", text, StringComparison.Ordinal);
    }
}