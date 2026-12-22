using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltModel;
using static Mist.Tests.Helpers.HandlingFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class ReadonlyValueUseTests
{
    private readonly HandlingFragments f = new();

    [Theory]
    [InlineData("passed to a method that changes it", "MIST0711")]
    [InlineData("passed on to a method that changes it", "MIST0711")]
    [InlineData("passed to a method that stores it", "MIST0711")]
    [InlineData("passed to a function value", "MIST0711")]
    [InlineData("second name", "MIST0710")]
    [InlineData("second name, field written", "MIST0710")]
    [InlineData("returned by a method", "MIST0710")]
    [InlineData("array", "MIST0710")]
    [InlineData("tuple", "MIST0710")]
    [InlineData("switch arm", "MIST0710")]
    [InlineData("pattern", "MIST0710")]
    [InlineData("static field", "MIST0712")]
    [InlineData("field of another object", "MIST0712")]
    [InlineData("object initializer", "MIST0712")]
    public void ReadonlyValueUnderAnotherNameKeepsTheRule(string shape, string expected)
    {
        var refusal = Assert.Single(f.Refusals(f.Box, box => Body(shape, box)));

        Assert.Equal(expected, refusal.Number.Value);
        Assert.Contains("readonly parameter 'p0'", refusal.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("passed to a method that changes it")]
    [InlineData("passed on to a method that changes it")]
    [InlineData("passed to a method that stores it")]
    [InlineData("passed to a function value")]
    [InlineData("second name")]
    [InlineData("second name, field written")]
    [InlineData("returned by a method")]
    [InlineData("array")]
    [InlineData("tuple")]
    [InlineData("switch arm")]
    [InlineData("pattern")]
    [InlineData("static field")]
    [InlineData("field of another object")]
    [InlineData("object initializer")]
    public void OrdinaryParameterIsFree(string shape)
    {
        Assert.Empty(f.Refusals(f.Box, box => Body(shape, box), isReadonly: false));
    }

    [Fact]
    public void ReachedValueIsReadonly()
    {
        var held = Named("held", f.Box);

        var refusal = Assert.Single(f.Refusals(f.Holder, holder => [Let(held, Field(holder, f.Kept)), Do(f.Clearing(Use(held)))]));

        Assert.Equal("MIST0710", refusal.Number.Value);
    }

    [Fact]
    public void ReadonlyLocalCountsLikeAParameter()
    {
        var box = Named("box", f.Box, isReadonly: true);

        var refusal = Assert.Single(f.Refusals(f.Int32, _ => [Let(box, New(f.Box)), Do(Calling(f.Wipe, Use(box)))]));

        Assert.Equal("MIST0711", refusal.Number.Value);
        Assert.Contains("readonly local variable 'box'", refusal.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ReadonlyValueMayBeReadPassedToReadersAndReturned()
    {
        var other = Named("other", f.Box);
        var items = Named("items", f.Int32);

        Assert.Empty(f.Refusals(f.Box, box =>
        [
            Do(Calling(f.Show, box)),
            Let(other, box),
            Let(items, Field(Use(other), f.Items)),
            Do(Calling(f.Show, Calling(f.Same, Use(other)))),
        ]));
    }

    [Fact]
    public void CopyOfAStructIsFree()
    {
        var other = Named("other", f.Pair);

        Assert.Empty(f.Refusals(f.Pair, pair => [Let(other, pair), Set(Field(Use(other), f.A), f.Number(5))]));
    }

    [Fact]
    public void ReassigningALocalEndsWhatItHeld()
    {
        var other = Named("other", f.Box);

        Assert.Empty(f.Refusals(f.Box, box => [Let(other, box), Set(Use(other), New(f.Box)), Do(f.Clearing(Use(other)))]));
    }

    [Fact]
    public void LocalIsReadonlyWhereOnePathGivesItTheValue()
    {
        var other = Named("other", f.Box);
        var condition = Named("condition", f.Int32);

        var refusal = Assert.Single(f.Refusals(f.Box, box =>
        [
            Let(condition, f.Number(1)),
            Let(other, New(f.Box)),
            new IfStatement(Use(condition), Block(Set(Use(other), box)), null),
            Do(f.Clearing(Use(other))),
        ]));

        Assert.Equal("MIST0710", refusal.Number.Value);
    }

    [Fact]
    public void LocalIsReadonlyWhereAnEarlierTurnOfALoopGivesItTheValue()
    {
        var other = Named("other", f.Box);
        var condition = Named("condition", f.Int32);

        var refusal = Assert.Single(f.Refusals(f.Box, box =>
        [
            Let(condition, f.Number(1)),
            Let(other, New(f.Box)),
            new WhileStatement(Use(condition), Block(Do(f.Clearing(Use(other))), Set(Use(other), box))),
        ]));

        Assert.Equal("MIST0710", refusal.Number.Value);
    }

    [Fact]
    public void DirectChangeKeepsItsOwnRefusal()
    {
        var refusal = Assert.Single(f.Refusals(f.Box, box => [Do(f.Clearing(box))]));

        Assert.Equal("MIST0253", refusal.Number.Value);
    }

    private Statement[] Body(string shape, Expression box)
    {
        var other = Named("other", f.Box);
        var holder = Named("holder", f.Holder);
        var tuple = OwnedSlotFragments.Tuple(f.Box, f.Int32);
        var pair = Named("pair", tuple);
        var array = new ConstructedType(new StructType("Array<>", "Standard", new Scope(null), null, null), [f.Box]);
        var boxes = Named("boxes", array);

        return shape switch
        {
            "passed to a method that changes it" => [Do(Calling(f.Wipe, box))],
            "passed on to a method that changes it" => [Do(Calling(f.Twice, box))],
            "passed to a method that stores it" => [Do(Calling(f.Keep, box))],
            "passed to a function value" => [Do(new InvocationExpression(Node(), Use(Named("change", new FunctionType([f.Box], f.Void))), [box], f.Void, null, [f.Box]))],
            "second name" => [Let(other, box), Do(f.Clearing(Use(other)))],
            "second name, field written" => [Let(other, box), Set(Field(Use(other), f.Items), f.Number(0))],
            "returned by a method" => [Do(f.Clearing(Calling(f.Same, box)))],
            "array" => [Let(boxes, new ArrayLiteralExpression(Node(), f.Box, [box], array)), Do(f.Clearing(new IndexExpression(Node(), Use(boxes), f.Number(0), f.Box)))],
            "tuple" => [Let(pair, new TupleLiteralExpression(Node(), [box, f.Number(1)], [null, null], tuple)), Do(f.Clearing(Field(Use(pair), tuple.PositionalFields[0])))],
            "switch arm" => [Let(other, f.Either(box, New(f.Box))), Do(f.Clearing(Use(other)))],
            "pattern" => [new IfStatement(new IsPatternExpression(Node(), box, new TypeTestPattern(Node(), f.Box, other), f.Int32), Block(Do(f.Clearing(Use(other)))), null)],
            "static field" => [Set(Static(f.Saved), box)],
            "field of another object" => [Let(holder, New(f.Holder)), Set(Field(Use(holder), f.Kept), box)],
            "object initializer" =>
            [
                Do(new NewExpression(Node(), f.Holder, [], null, [new ObjectInitializerAssignment(Node(), "Kept", box, f.Box, member: new FieldResult(f.Kept, f.Holder, []))], null)),
            ],
            _ => throw new ArgumentOutOfRangeException(nameof(shape)),
        };
    }
}