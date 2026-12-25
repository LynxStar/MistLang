using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class FlagReadDecisionTests
{
    private readonly HandBuiltModel model = new();
    private readonly EnumType access;

    public FlagReadDecisionTests()
    {
        access = HandBuiltModel.Enum("Access", model.Type("Int32"));
        access.IsFlags = true;
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    [InlineData(3, false)]
    [InlineData(int.MinValue, false)]
    public void AMemberNamesNoFlagOnlyWhereItHoldsZero(int value, bool expected)
    {
        Assert.Equal(expected, FlagReadDecision.NamesNoFlag(Member("Probed", value)));
    }

    [Fact]
    public void AnEmptyLiteralNamesNoFlag()
    {
        Assert.True(FlagReadDecision.NamesNoFlag(Literal()));
    }

    [Fact]
    public void AnIndexThatOnlyTurnsOutToHaveNothingOnIsLeftToTheProgram()
    {
        Assert.False(FlagReadDecision.NamesNoFlag(Literal(Member("None", 0))));
        Assert.False(FlagReadDecision.NamesNoFlag(Literal(Literal())));
        Assert.False(FlagReadDecision.NamesNoFlag(Local("wanted")));
    }

    [Fact]
    public void AReceiverIsSpelledWhereItHasAName()
    {
        var options = Local("options");

        Assert.Equal("options", FlagReadDecision.Spelled(options));
        Assert.Equal("options.Skipped", FlagReadDecision.Spelled(new MemberAccessExpression(HandBuiltModel.Node(), options, "Skipped", access)));
        Assert.Equal("x", FlagReadDecision.Spelled(new CoalesceExpression(HandBuiltModel.Node(), options, options, access)));
    }

    private MemberAccessExpression Member(string name, int value)
    {
        var member = new EnumMember(name, false, HandBuiltModel.Literal(model.Type("Int32"), value));
        return new MemberAccessExpression(HandBuiltModel.Node(), new TypeReferenceExpression(HandBuiltModel.Node(), access), name, access, member: new EnumMemberResult(member, access));
    }

    private FlagsLiteralExpression Literal(params Expression[] elements)
    {
        return new FlagsLiteralExpression(HandBuiltModel.Node(), elements, access);
    }

    private LocalReferenceExpression Local(string name)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable(name, access));
    }
}