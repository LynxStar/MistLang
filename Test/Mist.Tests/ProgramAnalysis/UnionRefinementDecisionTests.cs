using System.Globalization;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class UnionRefinementDecisionTests
{
    private readonly HandBuiltRefinements h = new();
    private readonly AbstractType holder = new("Holder<>", "Probe", new Scope(null), null, null);
    private readonly AbstractType named = new("Named", "Probe", new Scope(null), null, null);
    private readonly AbstractType titled = new("Titled", "Probe", new Scope(null), null, null);
    private readonly ClassType person = HandBuiltModel.Class("Person");

    public UnionRefinementDecisionTests()
    {
        holder.TypeParametersList.Add(new TypeParameter("T", 0, holder.Scope, holder));
        person.BaseAbstractTypes.Add((MistType)Holder(h.Int));
        person.BaseAbstractTypes.Add(named);
        person.BaseAbstractTypes.Add(titled);
    }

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

    [Theory]
    [InlineData("Adult, IntHolder", null, true)]
    [InlineData("Adult, StringHolder", "MIST0272", false)]
    [InlineData("Adult, String", "MIST0272", false)]
    public void AnArmNamesTheConstructedAbstractItsValueFits(string target, string? expected, bool entersAsHolder)
    {
        Assert.Equal((expected, entersAsHolder ? Holder(h.Int).Name : null), Judged("Person", target, PlainEntry.Arm));
    }

    [Theory]
    [InlineData("Adult, IntHolder, Named", null)]
    [InlineData("Adult, Named, Titled", null)]
    [InlineData("Adult, IntHolder, Named, String", null)]
    [InlineData("Adult, StringHolder, String", "MIST0272")]
    public void AnArmThatFitsUnrelatedAbstractsEntersWithNoneNamed(string target, string? expected)
    {
        Assert.Equal((expected, null), Judged("Person", target, PlainEntry.Arm));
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
            "Person" => person,
            "Adult" => HandBuiltRefinements.RefinePattern(person, new PropertyPattern(HandBuiltModel.Node(), person,
                [new PropertySubpattern(HandBuiltModel.Node(), "Age", h.Compare(h.Int, ComparisonKind.GreaterThanOrEqual, 18L), h.Int, new NotFoundResult())]), name),
            "Named" => named,
            "Titled" => titled,
            "IntHolder" => Holder(h.Int),
            "StringHolder" => Holder(h.String),
            _ => h.Built.Type(name),
        };
    }

    private IMistType Holder(IMistType held)
    {
        return h.Built.Interner.GetOrCreateConstructedType(holder, [held]);
    }
}