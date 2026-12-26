using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

public sealed class ImpossiblePatternTests
{
    private readonly HandBuiltRefinements h = new();

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("Int32", 5, 3, true)]
    [InlineData("Int32", 3, 5, false)]
    [InlineData("Int32", 3, 4, true)]
    [InlineData("Double", 5.0, 3.0, true)]
    [InlineData("Double", 3.0, 4.0, false)]
    [InlineData("UInt64", 5, 3, true)]
    [InlineData("unknown", 5, 3, true)]
    [InlineData("unknown", 3, 5, false)]
    [InlineData("T", 5, 6, false)]
    [InlineData("optional", 5, 3, true)]
    [InlineData("optional", 3, 5, false)]
    public void ARangeIsImpossibleWhereNoValueLiesInIt(string input, object above, object below, bool expected)
    {
        var type = Named(input);

        Assert.Equal(expected, PatternAnalyzer.MatchesNothing(Between(type, above, below), type));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("> 0L and > 2147483647", false)]
    [InlineData("> 2147483647L and > 0", false)]
    [InlineData("> 0L and (> 2147483647 and > 1)", false)]
    [InlineData("not > 5 and > 10L", false)]
    [InlineData("not > 5 and long and > 10", false)]
    [InlineData("(> 0L or > 1L) and > 2147483647", false)]
    [InlineData("long and > 2147483647", false)]
    [InlineData("> 5L and < 3", true)]
    [InlineData("not > 5 and > 10L and < 7", true)]
    [InlineData("(> 5L and < 3) and > 1", true)]
    [InlineData("> 2147483647 and > 0L", true)]
    public void ALaterConstantOverUnknownIsReadAtTheTypeAlreadySettled(string shape, bool expected)
    {
        IMistType open = UnknownType.Instance;
        var wide = h.Built.Type("Int64");
        var notAboveFive = new NegatedPattern(HandBuiltModel.Node(), open, Above(h.Int, 5));
        var isLong = new TypeTestPattern(HandBuiltModel.Node(), wide, null);

        var pattern = shape switch
        {
            "> 0L and > 2147483647" => Every(open, Above(wide, 0L), Above(h.Int, int.MaxValue)),
            "> 2147483647L and > 0" => Every(open, Above(wide, 2147483647L), Above(h.Int, 0)),
            "> 0L and (> 2147483647 and > 1)" => Every(open, Above(wide, 0L), Every(open, Above(h.Int, int.MaxValue), Above(h.Int, 1))),
            "not > 5 and > 10L" => Every(open, notAboveFive, Above(wide, 10L)),
            "not > 5 and long and > 10" => Every(open, notAboveFive, isLong, Above(h.Int, 10)),
            "(> 0L or > 1L) and > 2147483647" => Every(
                open, new DisjunctionPattern(HandBuiltModel.Node(), open, [Above(wide, 0L), Above(wide, 1L)]), Above(h.Int, int.MaxValue)),
            "long and > 2147483647" => Every(open, isLong, Above(h.Int, int.MaxValue)),
            "> 5L and < 3" => Every(open, Above(wide, 5L), h.Compare(h.Int, ComparisonKind.LessThan, 3)),
            "not > 5 and > 10L and < 7" => Every(open, notAboveFive, Above(wide, 10L), h.Compare(h.Int, ComparisonKind.LessThan, 7)),
            "(> 5L and < 3) and > 1" => Every(open, Every(open, Above(wide, 5L), h.Compare(h.Int, ComparisonKind.LessThan, 3)), Above(h.Int, 1)),
            _ => Every(open, Above(h.Int, int.MaxValue), Above(wide, 0L)),
        };

        Assert.Equal(expected, PatternAnalyzer.MatchesNothing(pattern, open));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("a range past the type", true)]
    [InlineData("the last value of the type", false)]
    [InlineData("an impossible range or a value", false)]
    [InlineData("not an impossible range", false)]
    [InlineData("an impossible element", true)]
    [InlineData("an impossible range of a type tested first", true)]
    [InlineData("an impossible element of an object", true)]
    [InlineData("a type test alone", false)]
    [InlineData("two members of an enum", false)]
    public void APatternIsImpossibleOnlyAsAWhole(string shape, bool expected)
    {
        var small = h.Built.Type("Byte");
        var none = Between(h.Int, 5, 3);
        var any = new CatchAllPattern(HandBuiltModel.Node(), h.Int, null);
        IMistType pair = new TupleType([h.Int, h.Int]);
        IMistType open = UnknownType.Instance;
        IMistType hue = HandBuiltModel.Enum("Hue", h.Int);
        var typed = Every(open, new TypeTestPattern(HandBuiltModel.Node(), h.Int, null), none);

        var (pattern, input) = shape switch
        {
            "a range past the type" => (h.Compare(small, ComparisonKind.GreaterThan, 255), small),
            "the last value of the type" => (h.Compare(small, ComparisonKind.GreaterThanOrEqual, 255), small),
            "an impossible range or a value" => (new DisjunctionPattern(HandBuiltModel.Node(), h.Int, [none, h.Compare(h.Int, ComparisonKind.Equal, 4)]), h.Int),
            "not an impossible range" => (new NegatedPattern(HandBuiltModel.Node(), h.Int, none), h.Int),
            "an impossible element" => (new TuplePattern(HandBuiltModel.Node(), [none, any], pair, null, null), pair),
            "an impossible range of a type tested first" => (typed, open),
            "an impossible element of an object" => (new TuplePattern(HandBuiltModel.Node(), [typed, any], open, pair, null), open),
            "a type test alone" => (new TypeTestPattern(HandBuiltModel.Node(), h.Between(h.Int, 5, 3), null, null, none), h.Int),
            _ => ((Pattern)Every(hue, h.Compare(hue, ComparisonKind.Equal, 1), h.Compare(hue, ComparisonKind.Equal, 2)), hue),
        };

        Assert.Equal(expected, PatternAnalyzer.MatchesNothing(pattern, input));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false, 200, "MIST0735")]
    [InlineData(true, 200, "MIST0735")]
    [InlineData(false, 300, "MIST0197")]
    [InlineData(true, 300, "MIST0197")]
    public void AnImpossiblePatternIsReportedOnceAfterIsAndInAnArm(bool arm, int above, string expected)
    {
        var small = h.Built.Type("Byte");
        var scrutinee = HandBuiltRefinements.Local(small);
        var pattern = Between(small, above, 100);

        Assert.Equal(expected, Assert.Single(Findings(arm, scrutinee, pattern)));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(true, false)]
    public void AWideRangeOverUnknownIsReportedOnlyWhereNothingLiesInIt(bool arm, bool canMatch)
    {
        IMistType open = UnknownType.Instance;
        var scrutinee = HandBuiltRefinements.Local(open);
        var pattern = Every(open, Above(h.Built.Type("Int64"), 0L), canMatch ? Above(h.Int, int.MaxValue) : h.Compare(h.Int, ComparisonKind.LessThan, 0));

        Assert.Equal(canMatch ? [] : ["MIST0735"], Findings(arm, scrutinee, pattern));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void SeparateReadsOfOnePropertyCanSatisfyDisjointRanges()
    {
        var probe = HandBuiltModel.Class("Probe");

        Assert.False(PatternAnalyzer.MatchesNothing(SeparateReads(probe), probe));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false)]
    [InlineData(true)]
    public void SeparateReadsAreAdmittedAfterIsAndInAnArm(bool arm)
    {
        var probe = HandBuiltModel.Class("Probe");

        Assert.Empty(Findings(arm, HandBuiltRefinements.Local(probe), SeparateReads(probe)));
    }

    private ConjunctionPattern SeparateReads(ClassType probe)
    {
        var single = h.Built.Type("Single");
        var property = new Property("X", single, new MemberModifiers()) { DeclaringType = probe, Getter = new PropertyAccessor() };

        PropertyPattern read(ComparisonKind kind, double bound)
        {
            var member = new PropertyResult(property, probe, []);
            var part = new PropertySubpattern(HandBuiltModel.Node(), "X", h.Compare(single, kind, bound), single, member);
            return new PropertyPattern(HandBuiltModel.Node(), probe, [part]);
        }

        return Every(probe, read(ComparisonKind.GreaterThan, 5.0), read(ComparisonKind.LessThan, 3.0));
    }

    private IEnumerable<string> Findings(bool arm, Expression scrutinee, Pattern pattern)
    {
        var rest = new CatchAllPattern(HandBuiltModel.Node(), scrutinee.Type, null);
        Expression asked = arm
            ? new SwitchExpression(HandBuiltModel.Node(), scrutinee,
                [new SwitchArm(HandBuiltModel.Node(), pattern, null, h.Literal(1)), new SwitchArm(HandBuiltModel.Node(), rest, null, h.Literal(2))], h.Int)
            : new IsPatternExpression(HandBuiltModel.Node(), scrutinee, pattern, h.Bool);

        return h.Built.Analyze(new PatternAnalyzer(), HandBuiltRefinements.Evaluate(asked)).Select(finding => finding.Number.Value);
    }

    private ComparisonPattern Above(IMistType type, object bound)
    {
        return h.Compare(type, ComparisonKind.GreaterThan, h.Literal(bound, type));
    }

    private IMistType Named(string name)
    {
        return name switch
        {
            "unknown" => UnknownType.Instance,
            "T" => new TypeParameter("T", 0, new Scope(null), null),
            "optional" => new UnionType([h.Int, h.Built.Type("Void")]),
            _ => h.Built.Type(name),
        };
    }

    private ConjunctionPattern Between(IMistType type, object above, object below)
    {
        return Every(type, h.Compare(type, ComparisonKind.GreaterThan, above), h.Compare(type, ComparisonKind.LessThan, below));
    }

    private static ConjunctionPattern Every(IMistType type, params Pattern[] operands)
    {
        return new ConjunctionPattern(HandBuiltModel.Node(), type, operands);
    }
}