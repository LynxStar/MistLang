using System.Globalization;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class UnionRefinementDecisionTests
{
    private readonly HandBuiltRefinements h = new();

    [Theory]
    [InlineData("3000", "Small, Int64", null, "Int64")]
    [InlineData("3", "Small, Int64", null, null)]
    [InlineData("Int32", "Small, Int64", null, "Int64")]
    [InlineData("Int32", "Small, Int32", null, null)]
    [InlineData("200", "Small, Byte", null, "Byte")]
    [InlineData("3000", "Small, Byte", "MIST0271", null)]
    [InlineData("Int32", "Small, Byte", "MIST0272", null)]
    [InlineData("200", "Small, Int64, Byte", null, "Byte")]
    [InlineData("3000", "Small, Int64, Double", null, "Int64")]
    [InlineData("3000", "Small, Int64, UInt64", null, "Int64")]
    [InlineData("3000", "Small, Single, Decimal", "MIST0271", null)]
    [InlineData("nope", "Seat, String", null, null)]
    [InlineData("3000", "Small, Seat", "MIST0271", null)]
    [InlineData("nope", "Small, Seat", "MIST0271", null)]
    [InlineData("50", "Small, Big", "MIST0271", null)]
    [InlineData("500", "Small, Big", null, null)]
    public void AValueNeedsToSatisfyOnlyOneConstituentRefinedOrNot(string value, string target, string? expected, string? spelled)
    {
        Assert.Equal((expected, spelled), Judged(value, target, PlainEntry.Factory));
    }

    [Theory]
    [InlineData(nameof(PlainEntry.None), "MIST0271", null)]
    [InlineData(nameof(PlainEntry.Factory), null, null)]
    [InlineData(nameof(PlainEntry.Conversion), null, "String")]
    [InlineData(nameof(PlainEntry.Arm), null, "String")]
    public void ThePlainConstituentIsNamedWhereThePositionWouldNotEnterItByItself(string entry, string? expected, string? spelled)
    {
        Assert.Equal((expected, spelled), Judged("nope", "Seat, String", Enum.Parse<PlainEntry>(entry)));
    }

    private (string? Diagnostic, string? Spelled) Judged(string value, string target, PlainEntry entry)
    {
        var union = h.Built.Interner.GetOrCreateUnionType([.. target.Split(", ").Select(Typed)]);
        Expression written = long.TryParse(value, CultureInfo.InvariantCulture, out var number) ? h.Literal(number)
            : value == "nope" ? h.Literal(value)
            : HandBuiltRefinements.Local(Typed(value));
        var known = Requirement.Constant(written) is { } constant ? Admitted.Exactly(constant) : Admitted.Everything;

        var refused = RefinementDecision.Judge(
            written, union, known, LiteralValue.Of(written), real: null, onConstraint: false, LiteralPredicates.MatchLimit, entry, out var spelled);

        return (refused?.Number.Value, spelled?.Name);
    }

    private IMistType Typed(string name)
    {
        return name switch
        {
            "Small" => h.Refine(h.Int, ComparisonKind.LessThan, 10L, name),
            "Big" => h.Refine(h.Int, ComparisonKind.GreaterThan, 100L, name),
            "Seat" => h.Regex("[A-Z][1-9]"),
            _ => h.Built.Type(name),
        };
    }
}