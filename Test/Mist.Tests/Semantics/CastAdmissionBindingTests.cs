using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class CastAdmissionBindingTests
{
    [Theory]
    [InlineData("(Priority)value", "Int32", "Priority", "Int32")]
    [InlineData("(Priority)7", "Int32", "Priority", "Int32")]
    [InlineData("(Priority)value", "Byte", "Priority", "Int32")]
    [InlineData("(Color)1", "Int32", "Color", "Byte")]
    [InlineData("(Priority)value", "Rival", "Priority", "Int32")]
    [InlineData("(Wide)value", "Priority", "Wide", "Int64")]
    [InlineData("(Priority)value", "Counter", "Priority", "Int32")]
    [InlineData("(Mixed)\"x\"", "String", "Mixed", "mixed backing")]
    [InlineData("(Priority)value", "Priority", "Priority", null)]
    public void EnumCastsRecordTheirLookupParameterAndOptionalResult(string source, string operand, string target, string? parameter)
    {
        var f = new BindingFragments();
        var fixture = new CastAdmissionModel(f.Built);
        f.Register(fixture.Type(target));
        _ = f.Local("value", fixture.Type(operand));
        var cast = Assert.IsType<CastExpression>(Bind(f, source));

        Assert.Same(fixture.Type(target), cast.TargetType);
        Assert.Null(cast.Operator);
        if(parameter is null)
        {
            Assert.Same(cast.TargetType, cast.Type);
            Assert.Null(cast.ParameterType);
        }
        else
        {
            Assert.Same(cast.TargetType, OptionalUnion.InnerType(cast.Type));
            Assert.Same(parameter == "mixed backing" ? ((EnumType)cast.TargetType).UnderlyingType : fixture.Type(parameter), cast.ParameterType);
        }
    }

    [Fact]
    public void CoalescingAnEnumLookupKeepsThePresentEnumAsItsResult()
    {
        var f = new BindingFragments();
        var fixture = new CastAdmissionModel(f.Built);
        var priority = fixture.Type("Priority");
        f.Register(priority);
        _ = f.Local("value", fixture.Type("Int32"));
        _ = f.Local("fallback", priority);

        var coalescing = Assert.IsType<CoalesceExpression>(Bind(f, "(Priority)value ?? fallback"));
        Assert.Same(priority, coalescing.Type);
        Assert.Same(priority, OptionalUnion.InnerType(coalescing.Left.Type));
    }

    [Theory]
    [InlineData("(Feet)value", "Reading", "Feet", "Meters", "Meters")]
    [InlineData("(Yards)value", "Reading", "Yards", "Meters", "Meters")]
    [InlineData("(Fathoms)value", "Counter", "Fathoms", "Double", "Int32")]
    [InlineData("(Fathoms)value", "Priority", "Fathoms", "Double", null)]
    [InlineData("(Crate)2", "Int32", "Crate", "Byte", null)]
    [InlineData("(Bin)2", "Int32", "Bin", "Byte", null)]
    [InlineData("(long)value", "Tally", "Int64", "Tally", null)]
    public void ADeclaredCastRecordsTheSelectedClosedParameterAndOperandConversion(
        string source, string operand, string target, string parameter, string? implicitResult)
    {
        var f = new BindingFragments();
        var fixture = new CastAdmissionModel(f.Built);
        if(target != "Int64")
        {
            f.Register(fixture.Type(target));
        }

        _ = f.Local("value", fixture.Type(operand));
        var cast = Assert.IsType<CastExpression>(Bind(f, source));

        Assert.Same(fixture.Operator(operand, target, parameter), cast.Operator);
        Assert.Same(fixture.Type(parameter), cast.ParameterType);
        if(implicitResult is not null)
        {
            var converted = Assert.IsType<ImplicitConversionExpression>(cast.Operand);
            Assert.Same(fixture.Type(operand), converted.Operand.Type);
            Assert.Same(fixture.Type(implicitResult), converted.Type);
        }
        else
        {
            Assert.Same(fixture.Type(operand), cast.Operand.Type);
        }
    }

    [Theory]
    [InlineData("(ulong)2", "Int32", "UInt64", 2)]
    [InlineData("(ulong)2L", "Int64", "UInt64", 2L)]
    [InlineData("(SmallAdult)20", "Int32", "SmallAdult", 20)]
    [InlineData("(byte?)2", "Int32", "Byte?", 2)]
    public void AConstantCastKeepsTheWrittenLiteralAndDestination(string source, string operand, string target, object value)
    {
        var f = new BindingFragments();
        var fixture = new CastAdmissionModel(f.Built);
        f.Register(fixture.Type("SByte"));
        f.Register(fixture.Type("UInt64"));
        f.Register(fixture.Type("SmallAdult"));
        var cast = Assert.IsType<CastExpression>(Bind(f, source));

        var literal = Assert.IsType<LiteralExpression>(cast.Operand);
        Assert.Same(fixture.Type(operand), literal.Type);
        Assert.Equal(value, literal.Value);
        Assert.Equal(fixture.Type(target).FullyQualifiedName, cast.TargetType.FullyQualifiedName);
        Assert.Null(cast.Operator);
    }

    [Fact]
    public void AConstantCastRetainsUnaryNegationOverItsPositiveLiteral()
    {
        var f = new BindingFragments();
        var target = f.Built.Type("SByte");
        var integer = f.Built.Type("Int32");
        f.Register(target);
        var cast = Assert.IsType<CastExpression>(Bind(f, "(sbyte)-1"));

        Assert.Same(target, cast.TargetType);
        Assert.Null(cast.Operator);
        var negated = Assert.IsType<UnaryExpression>(cast.Operand);
        Assert.Equal(UnaryOperatorKind.Negate, negated.OperatorKind);
        Assert.Same(integer, negated.Type);
        var literal = Assert.IsType<LiteralExpression>(negated.Operand);
        Assert.Same(integer, literal.Type);
        Assert.Equal(1, literal.Value);
    }

    private static Expression Bind(BindingFragments f, string syntax)
    {
        var expression = ExpressionBinder.BindExpression(ParsedSyntax.Expression(syntax), f.Binding, f.Builder);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
        return expression;
    }
}