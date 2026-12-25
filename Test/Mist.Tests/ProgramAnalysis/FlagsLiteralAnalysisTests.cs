using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class FlagsLiteralAnalysisTests
{
    private readonly FlagsFragments f = new();

    [Theory]
    [InlineData("read", null)]
    [InlineData("shared", "MIST0158")]
    [InlineData("number", "MIST0158")]
    [InlineData("maybe", "MIST0157")]
    public void EachElementHasToBeAValueOfTheEnum(string element, string? refusal)
    {
        var literal = f.Bind(FlagsFragments.Literal(FlagsFragments.Local("read"), FlagsFragments.Local(element)), f.Access);

        var findings = f.Built.Analyze(new AssignabilityAnalyzer(), literal);

        Assert.Equal(refusal is null ? [] : [refusal], findings.Select(finding => finding.Number.Value));
    }

    [Theory]
    [InlineData("the enum", true)]
    [InlineData("optional", true)]
    [InlineData("another flags enum", false)]
    [InlineData("number", false)]
    public void AnArrayRefusedForItsEnumIsToldToWriteTheLiteralThere(string target, bool told)
    {
        var wanted = target switch
        {
            "the enum" => f.Access,
            "optional" => f.Optional(f.Access),
            "another flags enum" => f.Share,
            _ => f.Integer,
        };
        var array = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("wanted", f.Array(f.Access)));
        var assignment = new AssignmentExpression(HandBuiltModel.Node(),
            new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("target", wanted)), array, wanted);

        var finding = Assert.Single(f.Built.Analyze(new AssignabilityAnalyzer(), assignment));

        Assert.Equal("MIST0157", finding.Number.Value);
        Assert.Equal(told, finding.Message.EndsWith(" Join the members with '|' or write 'default'.", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("the enum", nameof(BinaryOperatorKind.Equal), true)]
    [InlineData("the enum", nameof(BinaryOperatorKind.NotEqual), true)]
    [InlineData("a refinement", nameof(BinaryOperatorKind.Equal), true)]
    [InlineData("the enum", nameof(BinaryOperatorKind.LessThan), false)]
    [InlineData("optional", nameof(BinaryOperatorKind.Equal), false)]
    [InlineData("another flags enum", nameof(BinaryOperatorKind.Equal), false)]
    [InlineData("an ordinary enum", nameof(BinaryOperatorKind.Equal), false)]
    [InlineData("number", nameof(BinaryOperatorKind.Equal), false)]
    public void AnArrayComparedWithItsEnumIsToldToWriteTheLiteralThere(string other, string kind, bool told)
    {
        var array = Value(f.Array(f.Access));
        var compared = Value(Other(other));

        foreach(var (left, right) in new[] { (array, compared), (compared, array) })
        {
            var binary = new BinaryExpression(HandBuiltModel.Node(), left, Enum.Parse<BinaryOperatorKind>(kind), right, ErrorType.Instance);

            AssertTold("MIST0200", told, f.Built.Analyze(new OperatorAnalyzer(), binary));
        }
    }

    [Theory]
    [InlineData("the enum", "MIST0150", true)]
    [InlineData("a refinement", "MIST0149", true)]
    [InlineData("optional", "MIST0149", false)]
    [InlineData("another flags enum", "MIST0150", false)]
    [InlineData("an ordinary enum", "MIST0150", false)]
    [InlineData("number", "MIST0149", false)]
    public void AnArrayCastToItsEnumIsToldToWriteTheLiteralThere(string target, string number, bool told)
    {
        AssertTold(number, told, f.Built.Analyze(new CastAnalyzer(), Cast(f.Access, Other(target))));
    }

    [Fact]
    public void AnArrayOfAnotherElementIsNotToldToWriteTheLiteral()
    {
        AssertTold("MIST0150", told: false, f.Built.Analyze(new CastAnalyzer(), Cast(f.Integer, f.Access)));
        AssertTold("MIST0200", told: false, f.Built.Analyze(new OperatorAnalyzer(),
            new BinaryExpression(HandBuiltModel.Node(), Value(f.Access), BinaryOperatorKind.Equal, Value(f.Array(f.Integer)), ErrorType.Instance)));
    }

    [Theory]
    [InlineData("flags", " Write 'x is Access.Hidden' or 'x is == Access.Hidden'.")]
    [InlineData("flags without a member", " Write 'x == default'.")]
    [InlineData("optional", "to match against it.")]
    [InlineData("ordinary", "to match against it.")]
    public void AListPatternOnAFlagsEnumIsToldWhatToWrite(string matched, string ending)
    {
        var ordinary = HandBuiltModel.Enum("Day", f.Integer);
        if(matched == "flags")
        {
            f.Access.MembersList.Add(new EnumMember("None", false, HandBuiltModel.Literal(f.Integer, 0L)));
            f.Access.MembersList.Add(new EnumMember("Hidden", false, HandBuiltModel.Literal(f.Integer, 2L)));
        }

        var scrutinee = matched switch
        {
            "optional" => f.Optional(f.Access),
            "ordinary" => ordinary,
            _ => f.Access,
        };

        _ = PatternBinder.Bind(FlagsFragments.Pattern(BindingFragments.At<ListPatternPrimaryPatternNode>()), scrutinee, f.Fragments.Binding, f.Fragments.Builder);

        var finding = Assert.Single(f.Fragments.Diagnostics.ToImmutableArray());
        Assert.Equal("MIST0356", finding.Number.Value);
        Assert.EndsWith(ending, finding.Message, StringComparison.Ordinal);
    }

    private IMistType Other(string described)
    {
        return described switch
        {
            "the enum" => f.Access,
            "a refinement" => HandBuiltModel.Refined(f.Access, "Reading"),
            "optional" => f.Optional(f.Access),
            "another flags enum" => f.Share,
            "an ordinary enum" => HandBuiltModel.Enum("Day", f.Integer),
            _ => f.Integer,
        };
    }

    private CastExpression Cast(IMistType element, IMistType target)
    {
        return new CastExpression(HandBuiltModel.Node(), Value(f.Array(element)), target, [], target is EnumType ? f.Optional(target) : target);
    }

    private static LocalReferenceExpression Value(IMistType type)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("value", type));
    }

    private static void AssertTold(string number, bool told, IEnumerable<Diagnostic> findings)
    {
        var finding = Assert.Single(findings);

        Assert.Equal(number, finding.Number.Value);
        Assert.Equal(told, finding.Message.EndsWith(" Join the members with '|' or write 'default'.", StringComparison.Ordinal));
    }
}