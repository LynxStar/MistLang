using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.Backends.CSharpTranspiler.Staged.Storage;
using Mist.Backends.CSharpTranspiler.Staged.Tree;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend.Staged.Storage;

[Trait("Tier", "1")]
public sealed class HeldStorageTests
{
    private readonly StructType tally = HandBuiltModel.Struct("Tally");

    private readonly ClassType box = HandBuiltModel.Class("Box");

    private static LoweredBlock Block(params LoweredStatement[] steps)
    {
        var block = new LoweredBlock("block");
        block.Statements.AddRange(steps);
        return block;
    }

    private LoweredBody Capturing(LoweredLocal self, bool nested, bool captured = true)
    {
        var function = new FunctionType([], box);
        var inner = new LoweredFunction("inner", [], Block(), box, captured ? [self] : []);
        var made = new LoweredLocal("made", function, LoweredLocalKind.Temporary, null);
        var outer = new LoweredFunction("outer", [], Block(new Declare("inner", made, new MakeFunction("inner", inner, function))), box, []);
        var held = new LoweredLocal("held", function, LoweredLocalKind.Temporary, null);
        var body = Block(new Declare("made", held, new MakeFunction("made", nested ? outer : inner, function)),
            new Evaluate("use", new Copy("use", new LocalValue("use", self))));
        return new LoweredBody("body", [], self, body, new BodyReferences([], [], [], false));
    }

    [Fact]
    public void AStructIsHeldByValueAndAClassByReference()
    {
        Assert.Equal(Held.ByValue, Representation.Holds(tally));
        Assert.Equal(Held.ByValue, Representation.Holds(new TupleType([tally, box])));
        Assert.Equal(Held.ByReference, Representation.Holds(box));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void HowANewtypeOrAnEnumIsHeldIsRefusedInsteadOfAnsweredAsAReference(bool newtype)
    {
        IMistType type = newtype ? HandBuiltModel.Newtype("Score", tally) : HandBuiltModel.Enum("Colour", HandBuiltModel.Class("Int32"));

        var refusal = Assert.Throws<UnsupportedConstructException>(() => Representation.Holds(type));

        Assert.Equal($"how a value of {type.Name} is held", refusal.Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AStructsReceiverNamedByAFunctionValueIsFound(bool nested)
    {
        var self = new LoweredLocal("this", tally, LoweredLocalKind.Self, null) { Passing = ArgumentPassing.Reference };

        Assert.True(TreeBuilder.CapturesOwnStorage(Capturing(self, nested)));
    }

    [Fact]
    public void AClassReceiverAndAReceiverUsedOutsideEveryFunctionAreNotCaptures()
    {
        var reference = new LoweredLocal("this", box, LoweredLocalKind.Self, null);
        var storage = new LoweredLocal("this", tally, LoweredLocalKind.Self, null) { Passing = ArgumentPassing.Reference };

        Assert.False(TreeBuilder.CapturesOwnStorage(Capturing(reference, nested: false)));
        Assert.False(TreeBuilder.CapturesOwnStorage(Capturing(storage, nested: false, captured: false)));
    }
}