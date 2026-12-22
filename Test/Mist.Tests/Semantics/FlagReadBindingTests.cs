using Mist.Generated;
using Mist.ProgramModel.Model.Expressions;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.BindingFragments;
using static Mist.Tests.Helpers.FlagsFragments;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class FlagReadBindingTests
{
    private readonly FlagsFragments f = new();

    [Theory]
    [InlineData("read")]
    [InlineData("reading")]
    public void AFlagsValueIndexedByAnotherIsABool(string receiver)
    {
        _ = f.Fragments.Local("reading", HandBuiltModel.Refined(f.Access, "Reading"));

        var read = Read(Local(receiver, Index(Local("write"))));

        Assert.Same(f.Built.Type("Boolean"), read.Type);
        Assert.Same(f.Access, read.FlagsType);
        Assert.Equal(receiver, LocalName(read.Receiver));
        Assert.Equal("write", LocalName(read.Flags));
        Assert.Empty(f.Errors);
    }

    [Fact]
    public void ALiteralIndexIsAValueOfTheReceiversEnumWhateverTheReadIsFor()
    {
        foreach(var target in new[] { null, f.Array(f.Access), f.Share })
        {
            var read = Assert.IsType<FlagReadExpression>(f.Bind(Local("read", Index(Literal(Local("read"), Literal(Local("write"))))), target));

            var flags = Assert.IsType<FlagsLiteralExpression>(read.Flags);
            Assert.Same(f.Access, flags.Type);
            _ = Assert.IsType<FlagsLiteralExpression>(flags.Elements[1]);
        }

        Assert.Empty(f.Errors);
    }

    [Fact]
    public void ALiteralIndexIsNoPartOfTheChoiceOfAnOverloadAroundIt()
    {
        var (read, wanted) = f.Fragments.Binding.Flags.Withhold(() => Read(Local("read", Index(Literal(Local("write"))))));

        _ = Assert.IsType<FlagsLiteralExpression>(read.Flags);
        Assert.False(wanted);
        Assert.Empty(f.Errors);
    }

    [Fact]
    public void ACallResultCanBeRead()
    {
        var api = HandBuiltModel.Class("Api");
        _ = Member(api, "Load", f.Access);
        _ = f.Fragments.Local("api", api);

        var read = Read(Local("api", Call("Load"), Index(Local("read"))));

        _ = Assert.IsType<InvocationExpression>(read.Receiver);
        Assert.Empty(f.Errors);
    }

    [Theory]
    [InlineData("optional")]
    [InlineData("ordinary")]
    [InlineData("the type itself")]
    public void WhatIsNotAFlagsValueCannotBeReadThisWay(string receiver)
    {
        _ = f.Fragments.Local("day", HandBuiltModel.Enum("Day", f.Integer));

        _ = Assert.IsType<ErrorExpression>(f.Bind(Local(receiver switch { "optional" => "maybe", "ordinary" => "day", _ => "Access" }, Index(Local("read")))));

        Assert.Equal(["MIST0354"], f.Errors);
    }

    [Theory]
    [InlineData("+=")]
    [InlineData("??=")]
    [InlineData("=:")]
    [InlineData("++")]
    public void AFlagIsNotAVariableThatCanBeChangedInPlace(string written)
    {
        _ = f.Fragments.Local("on", f.Built.Type("Boolean"));

        _ = f.Bind(written == "++"
            ? Local("read", Index(Local("write")), new IncrementSuffixPostfixSuffixNode { Operator = Token(written) })
            : Assign(Local("read", Index(Local("write"))), written, Local("on")));

        var finding = Assert.Single(f.Fragments.Diagnostics.ToImmutableArray());
        Assert.Equal("MIST0700", finding.Number.Value);
        Assert.Equal("A flag is not a variable of its own. Assign it with '=', or pass 'read'.", finding.Message);
    }

    [Fact]
    public void AnAssignmentKeepsTheReadAsItsTarget()
    {
        _ = f.Fragments.Local("on", f.Built.Type("Boolean"));

        var assignment = Assert.IsType<AssignmentExpression>(f.Bind(Assign(Local("read", Index(Local("write"))), "=", Local("on"))));

        _ = Assert.IsType<FlagReadExpression>(assignment.Target);
        Assert.Empty(f.Errors);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AReadOfWhatAlreadyFailedIsNotASecondMistake(bool receiver)
    {
        _ = f.Fragments.Local("broken", f.Access, failed: true);

        _ = Assert.IsType<ErrorExpression>(f.Bind(receiver ? Local("broken", Index(Local("read"))) : Local("read", Index(Local("broken")))));

        Assert.Empty(f.Errors);
    }

    private FlagReadExpression Read(ExpressionNode expression)
    {
        return Assert.IsType<FlagReadExpression>(f.Bind(expression));
    }

    private static string LocalName(Expression expression)
    {
        return Assert.IsType<LocalReferenceExpression>(expression).Local.Name;
    }
}