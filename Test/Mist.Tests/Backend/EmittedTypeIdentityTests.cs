using Mist.Backends.CSharpTranspiler.AmbientProvider.Conversions;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class EmittedTypeIdentityTests
{
    [Fact]
    public void AProjectedTupleInAFunctionResultUsesTheEmittedRootInEachSlot()
    {
        var root = new ClassType("Object", "System", null, null, null);
        var pair = new StructType("ValueTuple<,>", "System", null, null, null);
        var item = HandBuiltModel.Class("Item");
        var written = new FunctionType([item], new TupleType([item, UnknownType.Instance]), isPure: true);
        var projected = new FunctionType([item], new ConstructedType(pair, [item, root]));
        var reversed = new FunctionType([item], new ConstructedType(pair, [root, item]));

        Assert.True(EmittedType.IsSame(written, projected, null));
        Assert.False(EmittedType.IsSame(written, reversed, null));
    }

    [Fact]
    public void ArrayArgumentsKeepTheElementAndEraseTheLength()
    {
        var array = new ClassType("Array<,>", "Standard", null, null, null);
        var integer = HandBuiltModel.Struct("Int32");
        var first = new ConstructedType(array, [integer, new LiftedType(integer, 1L)]);
        var longer = new ConstructedType(array, [integer, new LiftedType(integer, 2L)]);
        var different = new ConstructedType(array, [HandBuiltModel.Struct("Byte"), new LiftedType(integer, 1L)]);

        Assert.True(EmittedType.IsSame(first, longer, null));
        Assert.False(EmittedType.IsSame(first, different, null));
    }

    [Fact]
    public void RepeatedRepresentationsOnlyRequireCoverageFromTheLeft()
    {
        var item = HandBuiltModel.Class("Item");
        var shape = new TupleType([item, item]);
        var repeated = new UnionType([new NamedTupleType(shape, ["a", null]), new NamedTupleType(shape, ["b", null])]);
        var wider = new UnionType([shape, item]);

        Assert.True(EmittedType.IsSame(repeated, wider, null));
        Assert.False(EmittedType.IsSame(wider, repeated, null));
    }
}