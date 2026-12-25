using System.Numerics;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class FlagPatternTests
{
    private readonly EnumType type = HandBuiltModel.Enum("Access", new HandBuiltModel().Type("Byte"));

    public FlagPatternTests()
    {
        type.IsFlags = true;
        type.OwnedFlags = 7;
        type.Packing = new PackedRegion(HandBuiltModel.Node(), true, null, null);
    }

    [Fact]
    public void ContainmentDoesNotImplyNumericEquality()
    {
        Assert.Null(Requirement.Of(Member(1)));
        Assert.NotNull(Requirement.Of(new ComparisonPattern(HandBuiltModel.Node(), type, ComparisonKind.Equal, HandBuiltModel.Literal(type.UnderlyingType!, 1)) { IsExactEquality = true }));
    }

    [Fact]
    public void AContainingArmCoversAnExactArmAndASuperset()
    {
        Assert.True(MatchedValues.Covered([Member(1)], Member(1, true), type));
        Assert.True(MatchedValues.Covered([Member(1)], Member(7), type));
        Assert.False(MatchedValues.Covered([Member(1, true)], Member(1), type));
        Assert.False(MatchedValues.Covered([Member(1)], Member(2), type));
    }

    [Fact]
    public void ZeroMatchesOnlyTheEmptySet()
    {
        Assert.False(MatchedValues.Covered([Member(0)], Member(1), type));
        Assert.True(MatchedValues.Covered([Member(0)], Member(0, true), type));
        Assert.True(MatchedValues.IsEmpty(new ConjunctionPattern(HandBuiltModel.Node(), type, [Member(0), Member(1)]), type));
    }

    [Theory]
    [InlineData(3)]
    [InlineData(65)]
    [InlineData(1000)]
    [InlineData(3000)]
    public void ContradictionsAreDecidedWithoutEnumeratingValues(int width)
    {
        type.OwnedFlags = (BigInteger.One << width) - 1;
        var all = Member(type.OwnedFlags);
        var denied = new NegatedPattern(HandBuiltModel.Node(), type, Member(1));
        var impossible = new ConjunctionPattern(HandBuiltModel.Node(), type, [all, denied]);

        Assert.True(MatchedValues.IsEmpty(impossible, type));
        Assert.NotNull(PatternAnalyzer.ArmFinding([], impossible, type, new HandBuiltModel().Interner));
    }

    [Fact]
    public void SingleFlagsAndZeroCoverEveryCombination()
    {
        var algebra = FlagSpaces.Of(type)!;
        var covered = algebra.Nothing;
        foreach(var pattern in new[] { Member(0), Member(1), Member(2), Member(4) })
        {
            covered = algebra.Or(covered, algebra.Read(pattern)!)!;
        }

        Assert.True(algebra.IsSubsetOf(algebra.Everything, covered));
    }

    [Fact]
    public void CompletenessRequiresZeroAndEveryFlagAndKeepsClrOpen()
    {
        var result = HandBuiltModel.Literal(type.UnderlyingType!, 1);
        var patterns = new[] { Member(0), Member(1), Member(2), Member(4) };
        SwitchExpression choice(IEnumerable<Pattern> cases)
        {
            return new SwitchExpression(HandBuiltModel.Node(), new DefaultExpression(HandBuiltModel.Node(), type), [.. cases.Select(pattern => new SwitchArm(HandBuiltModel.Node(), pattern, null, result))], result.Type);
        }

        Assert.Same(type, choice(patterns).Scrutinee.Type);
        Assert.Empty(FiniteCoverage.Missing(type, patterns)!);
        Assert.Empty(ExhaustivenessAnalyzer.Missing(choice(patterns))!);
        Assert.NotEmpty(ExhaustivenessAnalyzer.Missing(choice(patterns.Skip(1)))!);
        type.Packing = null;
        Assert.NotEmpty(ExhaustivenessAnalyzer.Missing(choice(patterns))!);
    }

    private ComparisonPattern Member(BigInteger bits, bool exact = false)
    {
        var member = new EnumMember("M" + bits, false, null) { FlagBits = bits };
        var expression = new MemberAccessExpression(HandBuiltModel.Node(), new TypeReferenceExpression(HandBuiltModel.Node(), type), member.Name, type, member: new EnumMemberResult(member, type));
        return new ComparisonPattern(HandBuiltModel.Node(), type, ComparisonKind.Equal, expression) { IsExactEquality = exact };
    }
}