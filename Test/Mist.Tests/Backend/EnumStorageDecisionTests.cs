using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class EnumStorageDecisionTests
{
    private readonly ClassType integer = new HandBuiltModel().Type("Int32");

    [Theory]
    [InlineData(-1, "0 1 2 3")]
    [InlineData(0, "0 1 2 3")]
    [InlineData(2, "2 3 0 1")]
    public void TheDefaultVariantIsTheOneAllZeroBitsRead(int marked, string numbers)
    {
        var type = Enum(4, marked);

        Assert.Equal(numbers, string.Join(" ", type.MembersList.Select(member => EnumNumbers.Of(type, member))));
        Assert.Same(type.MembersList[Math.Max(0, marked)], EnumNumbers.Zero(type));
    }

    [Theory]
    [InlineData(1, "byte")]
    [InlineData(256, "byte")]
    [InlineData(257, "ushort")]
    [InlineData(65536, "ushort")]
    [InlineData(65537, "uint")]
    public void TheNumberIsTheSmallestThatCountsTheVariants(int count, string storage)
    {
        Assert.Equal(storage, EnumNumbers.Storage(Enum(count)));
    }

    [Fact]
    public void AnEnumHoldsNothingButItsNumber()
    {
        var emitted = Emit(Enum(2, marked: 1));

        Assert.StartsWith("public readonly struct Words : System.IEquatable<Words>", emitted, StringComparison.Ordinal);
        Assert.Contains("public static readonly Words M0 = new Words { numberλ = 1 };", emitted, StringComparison.Ordinal);
        Assert.Contains("public static readonly Words M1 = new Words { numberλ = 0 };", emitted, StringComparison.Ordinal);
        _ = Assert.Single(emitted.Split((char)10), line => line.Contains("{ get; init; }", StringComparison.Ordinal));
    }

    [Fact]
    public void AValueReadFromOutsideIsTheVariantThatHoldsItOrAnError()
    {
        var emitted = Emit(Enum(2));

        Assert.Contains("[System.Text.Json.Serialization.JsonConstructor]", emitted, StringComparison.Ordinal);
        Assert.Contains("(Words?)value ?? throw new System.Text.Json.JsonException(", emitted, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void OnlyAnEnumWithComputedValuesCanNameTheVariantItWrites(bool constant, bool names)
    {
        var emitted = Emit(Computed(constant));

        Assert.Equal(names, emitted.Contains("JsonPropertyName(\"Member\")", StringComparison.Ordinal));
        Assert.Equal(names, emitted.Contains("(member is null || member == \"M1\") && Equals(", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("integer", false)]
    [InlineData("class", true)]
    [InlineData("string", false)]
    [InlineData("union of integer", false)]
    [InlineData("union of class", true)]
    public void AValueOfAClassIsReadByItsText(string underlying, bool byText)
    {
        var type = Enum(2);
        var point = HandBuiltModel.Class("Point");
        type.UnderlyingType = underlying switch
        {
            "integer" => integer,
            "class" => point,
            "string" => new HandBuiltModel().Type("String"),
            "union of integer" => new UnionType([integer, new HandBuiltModel().Type("Void")]),
            _ => new UnionType([integer, point]),
        };

        Assert.Equal(byText, EnumEmitter.ReadsByText(type.UnderlyingType));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void OnlyComputedValuesAreComparedForEquality(bool constant, bool compared)
    {
        Assert.Equal(compared, Emit(Computed(constant)).Contains("Default.Equals(Value, other.Value)", StringComparison.Ordinal));
    }

    private EnumType Enum(int count, int marked = -1)
    {
        var type = new EnumType("Words", "Probe", null, null, null) { Assembly = new MistAssembly("Probe", MistAssemblyKind.Self), UnderlyingType = integer };
        type.MembersList.AddRange(Enumerable.Range(0, count).Select(i => new EnumMember($"M{i}", i == marked, HandBuiltModel.Literal(integer, i))));
        return type;
    }

    private EnumType Computed(bool constant)
    {
        var type = Enum(2);
        type.MembersList[1].Value = constant ? HandBuiltModel.Literal(integer, 1)
            : new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("n", integer));
        return type;
    }

    private static string Emit(EnumType type)
    {
        var writer = new CSharpWriter();
        EnumEmitter.Emit(type, writer, new DiagnosticBag());
        return writer.ToString();
    }
}