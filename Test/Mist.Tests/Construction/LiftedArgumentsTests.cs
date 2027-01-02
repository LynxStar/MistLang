using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Construction;

[Trait("Tier", "1")]
public sealed class LiftedArgumentsTests
{
    private readonly RecordedArguments entities = new();

    [Theory]
    [InlineData("0", "signed:0")]
    [InlineData("3000000000", "signed:3000000000")]
    [InlineData("5u", "signed:5")]
    [InlineData("9223372036854775807", "signed:9223372036854775807")]
    [InlineData("9223372036854775808", "unsigned:9223372036854775808")]
    [InlineData("18446744073709551615", "unsigned:18446744073709551615")]
    [InlineData("-0", "signed:0")]
    [InlineData("-7", "signed:-7")]
    [InlineData("-9223372036854775807", "signed:-9223372036854775807")]
    [InlineData("-9223372036854775808", "signed:-9223372036854775808")]
    [InlineData("0xFF", "signed:255")]
    [InlineData("0x8000_0000_0000_0000", "unsigned:9223372036854775808")]
    [InlineData("0b101", "signed:5")]
    [InlineData("true", "boolean:True")]
    [InlineData("false", "boolean:False")]
    [InlineData("'x'", "character:'x'")]
    [InlineData("[]", "pack:")]
    [InlineData("[Plain]", "Plain pack:Plain")]
    [InlineData("[Plain, Other, Plain]", "Plain Other Plain pack:Plain,Other,Plain")]
    public void ALiteralOrPackIsLiftedWithItsExactValue(string written, string expected)
    {
        var lifted = LiftedArguments.Lift(RecordedArguments.Written($"<{written}>").TypeArgument, entities);

        Assert.Equal(expected, string.Join(" ", entities.Log));
        Assert.Same(entities.Named(entities.Log[^1]), lifted);
    }

    [Theory]
    [InlineData("18446744073709551616", "unsigned")]
    [InlineData("0x1_0000_0000_0000_0000", "unsigned")]
    [InlineData("-9223372036854775809", "signed")]
    [InlineData("-18446744073709551616", "signed")]
    public void AnIntegerPastItsLimitIsRefusedAsWritten(string written, string range)
    {
        var node = RecordedArguments.Written($"<{written}>").TypeArgument;

        Assert.Same(ErrorType.Instance, LiftedArguments.Lift(node, entities));

        Assert.Equal([$"refuse-range:{written}:{range}"], entities.Log);
        Assert.Same(node, Assert.Single(entities.Refused));
    }

    [Theory]
    [InlineData("Plain")]
    [InlineData("borrowed Plain")]
    public void AWrittenTypeIsNotLifted(string written)
    {
        Assert.Null(LiftedArguments.Lift(RecordedArguments.Written($"<{written}>").TypeArgument, entities));
        Assert.Empty(entities.Log);
    }
}