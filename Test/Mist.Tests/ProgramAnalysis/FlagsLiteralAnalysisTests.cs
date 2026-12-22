using Mist.Generated;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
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
        Assert.Equal(told, finding.Message.EndsWith(" Write the members as an array literal here.", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("flags", " Write 'x == [Access.Hidden]'.")]
    [InlineData("flags without a member", " Write 'x == []'.")]
    [InlineData("optional", "to match against it.")]
    [InlineData("ordinary", "to match against it.")]
    public void AListPatternOnAFlagsEnumIsToldToCompare(string matched, string ending)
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
}