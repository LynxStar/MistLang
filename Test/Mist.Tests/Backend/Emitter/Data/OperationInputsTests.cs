using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend.Emitter.Data;

[Trait("Tier", "1")]
public sealed class OperationInputsTests
{
    private static List<object> Inputs(Operation operation)
    {
        var inputs = new List<object>();
        Assert.True(OperationInputs.Visit(operation, operand => inputs.Add(operand), target => inputs.Add(target),
            inputs.Add, type => inputs.Add(("implicit", type)), inputs.Add));
        return inputs;
    }

    [Fact]
    public void CallVisitsHolderThenClosedTargetThenArgumentsWithTheirPassingModes()
    {
        var owner = HandBuiltModel.Class("Box");
        var item = HandBuiltModel.Class("Item");
        var key = new MethodKey(new Method("Swap", item, [], default), owner, [item]);
        var receiver = new LocalPlace(null, new LoweredLocal("box", owner, LoweredLocalKind.Parameter, null));
        var value = new LoweredArgument(new Constant(null, null, item), ArgumentPassing.Value, null);
        var place = new LocalPlace(null, new LoweredLocal("item", item, LoweredLocalKind.Parameter, null));
        var reference = new LoweredArgument(place, ArgumentPassing.Reference, null);
        var output = new LoweredArgument(place, ArgumentPassing.Output, null);
        var readOnly = new LoweredArgument(place, ArgumentPassing.ReadonlyReference, null);
        var call = new Call(null, key, receiver, [value, reference, output, readOnly], item);

        Assert.Equal<object>([
            new OperandInput(receiver, OperandRole.Holder),
            new TargetInput(key, receiver, TargetTypes.OwnerAndArguments),
            new OperandInput(value.Value, OperandRole.Value, value),
            new OperandInput(place, OperandRole.Location, reference),
            new OperandInput(place, OperandRole.Location, output),
            new OperandInput(place, OperandRole.Location, readOnly),
        ], Inputs(call));
    }

    [Fact]
    public void AStaticPropertyHasNoHolderAndDiscoversOnlyItsOwner()
    {
        var owner = HandBuiltModel.Class("Box");
        var key = new MethodKey(new Method("Empty", owner, [], default), owner, []);

        Assert.Equal<object>([new TargetInput(key, null, TargetTypes.Owner)], Inputs(new GetProperty(null, key, null, owner)));
    }

    [Fact]
    public void ConstructionWithoutAnExplicitTargetExposesItsTypeBeforeItsArguments()
    {
        var type = HandBuiltModel.Class("View");
        var item = new Constant(null, 1, HandBuiltModel.Class("Int32"));
        var argument = new LoweredArgument(item, ArgumentPassing.Value, null);

        Assert.Equal<object>([("implicit", (IMistType)type), new OperandInput(item, OperandRole.Value, argument)],
            Inputs(new Construct(null, type, null, [argument])));
    }

    [Fact]
    public void ACloneUsesItsReceiverOnceAsAValue()
    {
        var type = HandBuiltModel.Class("Item");
        var key = new MethodKey(new Method("Clone", type, [], default), type, []);
        var value = new Constant(null, null, type);

        Assert.Equal<object>([new OperandInput(value), new TargetInput(key, value, TargetTypes.None)],
            Inputs(new Clone(null, value) { Target = key }));
    }

    [Fact]
    public void ReadingAPlaceNeedsALocation()
    {
        var local = new LoweredLocal("item", HandBuiltModel.Class("Item"), LoweredLocalKind.Parameter, null);
        var place = new LocalPlace(null, local);

        Assert.Equal<object>([new OperandInput(place, OperandRole.Location)], Inputs(new Read(null, place)));
    }

    [Fact]
    public void AllocationDiscoversTheElementBeforeTheSizeAndATestDiscoversTheTypeAfterTheValue()
    {
        var item = HandBuiltModel.Class("Item");
        var size = new Constant(null, 1, HandBuiltModel.Class("Int32"));
        var value = new Constant(null, null, HandBuiltModel.Class("Object"));

        Assert.Equal<object>([item, new OperandInput(size)], Inputs(new AllocateArray("array", item, size, HandBuiltModel.Class("Array"))));
        Assert.Equal<object>([new OperandInput(value), item], Inputs(new Test("test", TestKind.IsType, value, item, HandBuiltModel.Class("Boolean"))));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CapturesAndInnerReadsStayInTheFunction(bool started)
    {
        var type = HandBuiltModel.Class("Item");
        var capture = new LoweredLocal("item", type, LoweredLocalKind.Parameter, null);
        var body = new LoweredBlock(null);
        body.Statements.Add(new Return(null, new LocalValue(null, capture)));
        var function = new LoweredFunction("nested", [], body, type, [capture]);
        Operation operation = started ? new Start("start", function, type) : new MakeFunction("make", function, type);

        Assert.Equal<object>([function], Inputs(operation));
    }
}