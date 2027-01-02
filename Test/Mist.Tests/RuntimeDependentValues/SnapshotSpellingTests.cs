using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.RuntimeDependentValues;

[Trait("Tier", "1")]
public sealed class SnapshotSpellingTests
{
    private readonly HandBuiltSlots slots = new();

    [Theory]
    [InlineData("alone", "int")]
    [InlineData("argument", "int[n]")]
    [InlineData("enclosing", "Outer<n>.Inner<int>")]
    [InlineData("union", "string | int[n]")]
    [InlineData("tuple", "(string, int[n])")]
    [InlineData("function parameter", "func<int[n], string>")]
    [InlineData("function result", "func<string, int[n]>")]
    public void AHeldParameterReplacesTheSuppliedSpellingWhereverItStands(string position, string expected)
    {
        var held = new ParameterValue(new Parameter("n", slots.Int), slots.Int, HandBuiltModel.Node());
        var text = slots.Refinements.String;
        var array = slots.ArrayOf(held);
        var outer = HandBuiltSlots.Generic(HandBuiltModel.Class("Outer"), "N", slots.Int);
        IMistType type = position switch
        {
            "alone" => held,
            "argument" => array,
            "enclosing" => new ConstructedType(HandBuiltModel.Class("Inner<>"), [slots.Int], new ConstructedType(outer, [held])),
            "union" => new UnionType([text, array]),
            "tuple" => new TupleType([text, array]),
            "function parameter" => new FunctionType([array], text),
            "function result" => new FunctionType([text], array),
            _ => throw new ArgumentOutOfRangeException(nameof(position)),
        };

        Assert.Equal(expected, DiagnosticSnapshot.Type(type, "supplied").Spelling);
    }

    [Fact]
    public void ACaptureBehindAQualifiedTypeKeepsTheSuppliedSpelling()
    {
        var held = new ParameterValue(new Parameter("n", slots.Int), slots.Int, HandBuiltModel.Node());
        var lease = new QualifiedType(slots.ArrayOf(held), OwnershipKind.Borrowed);

        Assert.Equal("supplied", DiagnosticSnapshot.Type(lease, "supplied").Spelling);
    }

    [Fact]
    public void AQualifiedSpellingKeepsTheWrittenArgumentsOfAHeldClosing()
    {
        var held = new ParameterValue(new Parameter("n", slots.Int), slots.Int, HandBuiltModel.Node());
        var ring = new ConstructedType(HandBuiltSlots.Generic(HandBuiltModel.Class("Ring"), "N", slots.Int), [held]);

        Assert.Equal("Probe.Ring<size>", DiagnosticSnapshot.QualifiedType(ring, "<size>").Spelling);
        Assert.Equal("Probe.Ring<n>", DiagnosticSnapshot.QualifiedType(ring, null).Spelling);
        Assert.Equal(DiagnosticSnapshot.Type(ring).Identity, DiagnosticSnapshot.QualifiedType(ring, "<size>").Identity);
    }
}