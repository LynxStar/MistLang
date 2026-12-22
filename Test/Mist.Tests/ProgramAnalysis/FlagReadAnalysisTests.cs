using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class FlagReadAnalysisTests
{
    private readonly FlagsFragments f = new();

    [Theory]
    [InlineData("member", "'Access.None' has no flag to test. Write 'found == []' to ask whether nothing is on.")]
    [InlineData("literal", "'[]' has no flag to test. Write 'found == []' to ask whether nothing is on.")]
    public void AnIndexThatNamesNoFlagIsRefusedAtTheIndex(string index, string message)
    {
        Expression flags = index == "member" ? Member("None", 0L, 37) : new FlagsLiteralExpression(HandBuiltModel.Node(37), [], f.Access);

        var finding = Assert.Single(f.Built.Analyze(new FlagReadAnalyzer(), Read(flags)));

        Assert.Equal("MIST0701", finding.Number.Value);
        Assert.Equal(message, finding.Message);
        Assert.Equal(38, finding.Position().Start.Column);
    }

    [Fact]
    public void AnIndexWithAFlagOrOneOnlyTheProgramKnowsIsAdmitted()
    {
        Assert.Empty(f.Built.Analyze(new FlagReadAnalyzer(), Read(Member("Read", 1L))));
        Assert.Empty(f.Built.Analyze(new FlagReadAnalyzer(), Read(Value("wanted"))));
    }

    [Fact]
    public void AssigningAFlagIsRefused()
    {
        var boolean = f.Built.Type("Boolean");
        var assignment = new AssignmentExpression(HandBuiltModel.Node(), Read(Value("wanted")), HandBuiltModel.Literal(boolean, true), boolean);

        var finding = Assert.Single(f.Built.Analyze(new PositionAnalyzer(), assignment));

        Assert.Equal("MIST0210", finding.Number.Value);
        Assert.StartsWith("Cannot assign to a flag of 'Access':", finding.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("ref local")]
    [InlineData("ref return")]
    [InlineData("ref rebind")]
    [InlineData("ref argument")]
    [InlineData("out argument")]
    public void AFlagCannotBeTakenByReference(string position)
    {
        var boolean = f.Built.Type("Boolean");
        var read = Read(Value("wanted"));
        object root = position switch
        {
            "ref local" => new LocalDeclarationStatement(new LocalVariable("alias", boolean) { IsRef = true }, read),
            "ref return" => new ReturnStatement(read, boolean, isRef: true),
            "ref rebind" => new RefRebindStatement(HandBuiltModel.Node(),
                new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("alias", boolean) { IsRef = true }), read),
            "ref argument" => Passing(read, ByRefDirection.Ref),
            _ => Passing(read, ByRefDirection.Out),
        };

        var finding = Assert.Single(f.Built.Analyze(new PositionAnalyzer(), root));

        Assert.Equal("MIST0703", finding.Number.Value);
        Assert.Equal("A flag is not a variable of its own. Assign it with '=', or pass 'found'.", finding.Message);
    }

    [Theory]
    [InlineData("read", null)]
    [InlineData("shared", "MIST0158")]
    [InlineData("number", "MIST0158")]
    [InlineData("maybe", "MIST0157")]
    public void TheIndexHasToBeAValueOfTheReceiversEnum(string index, string? refusal)
    {
        var read = f.Bind(FlagsFragments.Local("read", FlagsFragments.Index(FlagsFragments.Local(index))));

        var findings = f.Built.Analyze(new AssignabilityAnalyzer(), read);

        Assert.Equal(refusal is null ? [] : [refusal], findings.Select(finding => finding.Number.Value));
    }

    private FlagReadExpression Read(Expression flags)
    {
        return new FlagReadExpression(HandBuiltModel.Node(), Value("found"), flags, f.Access, f.Built.Type("Boolean"));
    }

    private MemberAccessExpression Member(string name, long value, int offset = 0)
    {
        var member = new EnumMember(name, false, HandBuiltModel.Literal(f.Integer, value));
        return new MemberAccessExpression(HandBuiltModel.Node(offset), new TypeReferenceExpression(HandBuiltModel.Node(), f.Access), name, f.Access, member: new EnumMemberResult(member, f.Access));
    }

    private LocalReferenceExpression Value(string name)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable(name, f.Access));
    }

    private InvocationExpression Passing(Expression argument, ByRefDirection direction)
    {
        var location = new Parameter("location", argument.Type, new ParameterModifier(false, true, OwnershipKind.Unrestricted, direction));
        var method = new Method("Exchange", f.Integer, [location], default);
        return new InvocationExpression(HandBuiltModel.Node(), HandBuiltModel.Literal(f.Integer), [argument], f.Integer, method, null);
    }
}