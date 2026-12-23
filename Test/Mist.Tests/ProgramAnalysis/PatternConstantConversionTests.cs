using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class PatternConstantConversionTests
{
    private readonly HandBuiltRefinements h = new();

    [Theory]
    [InlineData("Int32", "Double", 3.5)]
    [InlineData("Int64", "Single", 3.5f)]
    [InlineData("Decimal", "Double", 3.5)]
    [InlineData("Int32", "Int64", 5000000000L)]
    [InlineData("Byte", "Int32", 300)]
    [InlineData("UInt32", "Int32", -1)]
    [InlineData("Char", "Int32", 65)]
    [InlineData("Byte", "Char", 'a')]
    public void AConstantTheNumberCannotRepresentIsRefused(string held, string constant, object value)
    {
        Assert.All(Findings(held, constant, value), finding => Assert.Equal("MIST0197", finding));
    }

    [Theory]
    [InlineData("Byte", "Int32", 255)]
    [InlineData("SByte", "Int32", -128)]
    [InlineData("Int64", "Int32", 5)]
    [InlineData("Int32", "Char", 'a')]
    [InlineData("Decimal", "Int32", 3)]
    [InlineData("Double", "Int64", 5000000000L)]
    [InlineData("Double", "Single", 3.5f)]
    [InlineData("Single", "Double", 3.5)]
    [InlineData("Single", "Int32", 3)]
    public void AConstantTheNumberCanRepresentIsAdmitted(string held, string constant, object value)
    {
        Assert.All(Findings(held, constant, value), Assert.Null);
    }

    [Fact]
    public void APositiveLongConstantReachesAnOptionalUnsignedLong()
    {
        Assert.Null(Finding(Optional("UInt64"), ComparisonKind.Equal, h.Literal(5000000000L, h.Built.Type("Int64"))));
        Assert.Equal("MIST0197", Finding(Optional("UInt64"), ComparisonKind.Equal, h.Literal(-5000000000L, h.Built.Type("Int64"))));
    }

    [Theory]
    [InlineData(100, null)]
    [InlineData(200, "MIST0197")]
    public void AComputedBoundIsJudgedByItsValue(int added, string? expected)
    {
        var bound = new BinaryExpression(HandBuiltModel.Node(), h.Literal(100), BinaryOperatorKind.Add, h.Literal(added), h.Int);

        Assert.Equal(expected, Finding(Optional("Byte"), ComparisonKind.LessThan, bound));
    }

    [Theory]
    [InlineData("Int32", "x", 0, "MIST0197")]
    [InlineData("Int32", true, 1, "MIST0197")]
    [InlineData("Double", "x", 0, "MIST0197")]
    [InlineData("Boolean", 1, 0, "MIST0197")]
    [InlineData("Boolean", true, 1, "MIST0196")]
    [InlineData("String", 5, 0, "MIST0197")]
    [InlineData("String", 'a', 0, "MIST0197")]
    [InlineData("String", 5, 1, "MIST0196")]
    [InlineData("String", "x", 1, "MIST0196")]
    [InlineData("Int32", 5, 0, null)]
    [InlineData("Boolean", true, 0, null)]
    [InlineData("String", "x", 0, null)]
    public void AnOptionalScalarMeetsOnlyALiteralOfItsOwnKind(string held, object value, int kind, string? expected)
    {
        Assert.Equal(expected, Finding(Optional(held), (ComparisonKind)kind, h.Literal(value)));
    }

    [Theory]
    [InlineData(typeof(ClassType), "Probe.Dog", "MIST0197", "MIST0196")]
    [InlineData(typeof(StructType), "Probe.Point", "MIST0197", "MIST0196")]
    [InlineData(typeof(AbstractType), "Probe.IShape", "MIST0197", "MIST0196")]
    [InlineData(typeof(AbstractType), "System.IComparable", null, null)]
    [InlineData(typeof(ClassType), "System.Text.StringBuilder", "MIST0197", "MIST0196")]
    [InlineData(typeof(StructType), "System.DateTime", "MIST0197", "MIST0196")]
    [InlineData(typeof(ClassType), "System.Object", null, null)]
    [InlineData(typeof(ClassType), "System.ValueType", null, null)]
    [InlineData(typeof(StructType), "System.IntPtr", null, null)]
    [InlineData(typeof(StructType), "System.UIntPtr", null, null)]
    public void AnOptionalOfADeclaredTypeMeetsALiteralOnlyWhereCSharpMightConvertIt(Type shape, string name, string? equal, string? ordered)
    {
        var kind = name.StartsWith("Probe.", StringComparison.Ordinal) ? MistAssemblyKind.Self : MistAssemblyKind.Ambient;
        var held = Declared(shape, name, kind);
        h.Built.Type("Int32").Assembly = new MistAssembly("System.Runtime", MistAssemblyKind.Ambient);
        var optional = new UnionType([held, h.Built.Type("Void")]);

        Assert.Equal(equal, Finding(optional, ComparisonKind.Equal, h.Literal(5)));
        Assert.Equal(ordered, Finding(optional, ComparisonKind.LessThan, h.Literal(5)));
    }

    [Theory]
    [InlineData("Int32", 5, null)]
    [InlineData("Int32", 'a', null)]
    [InlineData("Int32", "x", "MIST0197")]
    [InlineData("String", "x", null)]
    [InlineData("String", 5, "MIST0197")]
    public void AnOptionalEnumMeetsALiteralOfItsUnderlyingKind(string underlying, object value, string? expected)
    {
        var optional = new UnionType([HandBuiltModel.Enum("Color", h.Built.Type(underlying)), h.Built.Type("Void")]);

        Assert.Equal(expected, Finding(optional, ComparisonKind.Equal, h.Literal(value)));
    }

    private IEnumerable<string?> Findings(string held, string constant, object value)
    {
        var bound = h.Literal(value, h.Built.Type(constant));

        return from kind in new[] { ComparisonKind.Equal, ComparisonKind.LessThan }
               from input in new[] { h.Built.Type(held), Optional(held) }
               select Finding(input, kind, bound);
    }

    private IMistType Optional(string held)
    {
        return new UnionType([h.Built.Type(held), h.Built.Type("Void")]);
    }

    private static MistType Declared(Type shape, string name, MistAssemblyKind kind)
    {
        var split = name.LastIndexOf('.');
        var (declared, space) = (name[(split + 1)..], name[..split]);
        MistType type = shape == typeof(AbstractType) ? new AbstractType(declared, space, new Scope(null), null, null)
            : shape == typeof(StructType) ? new StructType(declared, space, new Scope(null), null, null)
            : new ClassType(declared, space, new Scope(null), null, null);
        type.Assembly = new MistAssembly("Probe", kind);
        return type;
    }

    private string? Finding(IMistType input, ComparisonKind kind, Expression bound)
    {
        return PatternAnalyzer.ComparisonFinding(h.Compare(input, kind, bound), input, h.Built.Interner)?.Number.Value;
    }
}