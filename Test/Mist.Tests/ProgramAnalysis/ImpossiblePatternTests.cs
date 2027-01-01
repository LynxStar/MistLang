using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Backend;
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

        Assert.Equal(expected, PatternAnalyzer.MatchesNothing(h.Built.Interner.Emitted, Between(type, above, below), type));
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

        Assert.Equal(expected, PatternAnalyzer.MatchesNothing(h.Built.Interner.Emitted, pattern, open));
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

        Assert.Equal(expected, PatternAnalyzer.MatchesNothing(h.Built.Interner.Emitted, pattern, input));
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

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("{ X: > 5 and < 3 }", true)]
    [InlineData("{ Next: { X: > 5 and < 3 } }", true)]
    [InlineData("{ X: > 5 and < 3 } or { X: < 0 and > 9 }", true)]
    [InlineData("{ X: > 5 } and { X: > 5 and < 3 }", true)]
    [InlineData("(> 5 and < 3, { X: 4 })", true)]
    [InlineData("[{ X: > 5 and < 3 }]", true)]
    [InlineData("object and { X: > 5 and < 3 }", true)]
    [InlineData("{ F: > 5, X: 4 } and { F: < 3 }", true)]
    [InlineData("{ X: > 5 } and { X: < 3 }", false)]
    [InlineData("{ X: > 5, X: < 3 }", false)]
    [InlineData("{ X: > 5 } and not { X: > 5 }", false)]
    [InlineData("{ Next: { X: > 5 } } and { Next: { X: < 3 } }", false)]
    [InlineData("{ Next: { F: > 5 } } and { Next: { F: < 3 } }", false)]
    [InlineData("({ X: > 5 } and { X: < 3 }, 4)", false)]
    [InlineData("[{ X: > 5 } and { X: < 3 }]", false)]
    [InlineData("{ X: > 5 and < 3 } or { X: 4 }", false)]
    [InlineData("not { X: > 5 and < 3 }", false)]
    public void OnlyOneReadOfAPropertyHoldsOneValue(string shape, bool expected)
    {
        var probe = HandBuiltModel.Class("Probe");
        IMistType open = UnknownType.Instance;
        IMistType pair = new TupleType([h.Int, probe]);
        IMistType turned = new TupleType([probe, h.Int]);
        var many = SizedSequenceTypes.ArrayOf(probe, null);
        var none = Between(h.Int, 5, 3);
        var above = Above(h.Int, 5);
        var below = h.Compare(h.Int, ComparisonKind.LessThan, 3);
        var four = h.Compare(h.Int, ComparisonKind.Equal, 4);

        PropertySubpattern part(LookupResult member, string name, Pattern asked, IMistType type)
        {
            return new PropertySubpattern(HandBuiltModel.Node(), name, asked, type, member);
        }

        var x = ReadOf("X", h.Int, probe);
        var next = ReadOf("Next", probe, probe);
        var field = new FieldResult(new Field("F", h.Int, OwnershipKind.Unrestricted, new MemberModifiers()) { DeclaringType = probe }, probe, []);

        PropertyPattern every(params PropertySubpattern[] parts)
        {
            return new PropertyPattern(HandBuiltModel.Node(), probe, parts);
        }

        PropertyPattern onX(Pattern asked)
        {
            return every(part(x, "X", asked, h.Int));
        }

        PropertyPattern onF(Pattern asked)
        {
            return every(part(field, "F", asked, h.Int));
        }

        PropertyPattern onNext(Pattern asked)
        {
            return every(part(next, "Next", asked, probe));
        }

        Pattern either(params Pattern[] operands)
        {
            return new DisjunctionPattern(HandBuiltModel.Node(), probe, operands);
        }

        ListPattern only(Pattern asked)
        {
            return new ListPattern(HandBuiltModel.Node(), [new ListPatternElement(asked, false, probe)], many);
        }

        var apart = Every(probe, onX(above), onX(below));

        var (pattern, input) = shape switch
        {
            "{ X: > 5 and < 3 }" => ((Pattern)onX(none), (IMistType)probe),
            "{ Next: { X: > 5 and < 3 } }" => (onNext(onX(none)), probe),
            "{ X: > 5 and < 3 } or { X: < 0 and > 9 }" => (either(onX(none), onX(Between(h.Int, 9, 0))), probe),
            "{ X: > 5 } and { X: > 5 and < 3 }" => (Every(probe, onX(above), onX(none)), probe),
            "(> 5 and < 3, { X: 4 })" => (new TuplePattern(HandBuiltModel.Node(), [none, onX(four)], pair, null, null), pair),
            "[{ X: > 5 and < 3 }]" => (only(onX(none)), many),
            "object and { X: > 5 and < 3 }" => (Every(open, new TypeTestPattern(HandBuiltModel.Node(), probe, null), onX(none)), open),
            "{ F: > 5, X: 4 } and { F: < 3 }" => (Every(probe, every(part(field, "F", above, h.Int), part(x, "X", four, h.Int)), onF(below)), probe),
            "{ X: > 5 } and { X: < 3 }" => (apart, probe),
            "{ X: > 5, X: < 3 }" => (every(part(x, "X", above, h.Int), part(x, "X", below, h.Int)), probe),
            "{ X: > 5 } and not { X: > 5 }" => (Every(probe, onX(above), new NegatedPattern(HandBuiltModel.Node(), probe, onX(above))), probe),
            "{ Next: { X: > 5 } } and { Next: { X: < 3 } }" => (Every(probe, onNext(onX(above)), onNext(onX(below))), probe),
            "{ Next: { F: > 5 } } and { Next: { F: < 3 } }" => (Every(probe, onNext(onF(above)), onNext(onF(below))), probe),
            "({ X: > 5 } and { X: < 3 }, 4)" => (new TuplePattern(HandBuiltModel.Node(), [apart, four], turned, null, null), turned),
            "[{ X: > 5 } and { X: < 3 }]" => (only(apart), many),
            "{ X: > 5 and < 3 } or { X: 4 }" => (either(onX(none), onX(four)), probe),
            _ => (new NegatedPattern(HandBuiltModel.Node(), probe, onX(none)), probe),
        };

        Assert.Equal(expected, PatternAnalyzer.MatchesNothing(h.Built.Interner.Emitted, pattern, input));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("T", "(not own, _)", false)]
    [InlineData("T", "not (own, _)", false)]
    [InlineData("T", "{ V: not own }", false)]
    [InlineData("T", "{ F: not own }", false)]
    [InlineData("T", "[not own]", false)]
    [InlineData("T", "(own and not own, _)", true)]
    [InlineData("T", "(not own, > 5 and < 3)", true)]
    [InlineData("Action", "(not own, _)", false)]
    [InlineData("Action", "{ F: not own }", false)]
    [InlineData("unknown", "(not own, _)", false)]
    [InlineData("Hue", "(not own, _)", true)]
    [InlineData("T : struct", "(not own, _)", true)]
    [InlineData("T : class", "(not own, _)", false)]
    [InlineData("Int32", "(not own, _)", true)]
    public void APartThatIsNotItsOwnTypeMatchesOnlyWhereItsValueCanBeAbsent(string type, string shape, bool expected)
    {
        var part = type switch
        {
            "Action" => new FunctionType([], h.Built.Type("Void")),
            "Hue" => HandBuiltModel.Enum("Hue", h.Int),
            "T : struct" => Constrained(TypeParameterConstraintKind.Struct),
            "T : class" => Constrained(TypeParameterConstraintKind.Class),
            _ => Named(type),
        };
        var probe = HandBuiltModel.Class("Probe");
        IMistType pair = new TupleType([part, h.Int]);
        var own = new TypeTestPattern(HandBuiltModel.Node(), part, null);
        var other = new NegatedPattern(HandBuiltModel.Node(), part, own);
        var any = new CatchAllPattern(HandBuiltModel.Node(), h.Int, null);
        var field = new FieldResult(new Field("F", part, OwnershipKind.Unrestricted, new MemberModifiers()) { DeclaringType = probe }, probe, []);

        TuplePattern both(Pattern first, Pattern second)
        {
            return new TuplePattern(HandBuiltModel.Node(), [first, second], pair, null, null);
        }

        PropertyPattern on(LookupResult member, string name)
        {
            return new PropertyPattern(HandBuiltModel.Node(), probe, [new PropertySubpattern(HandBuiltModel.Node(), name, other, part, member)]);
        }

        var (pattern, input) = shape switch
        {
            "(not own, _)" => ((Pattern)both(other, any), pair),
            "not (own, _)" => (new NegatedPattern(HandBuiltModel.Node(), pair, both(own, any)), pair),
            "{ V: not own }" => (on(ReadOf("V", part, probe), "V"), probe),
            "{ F: not own }" => (on(field, "F"), probe),
            "[not own]" => (new ListPattern(HandBuiltModel.Node(), [new ListPatternElement(other, false, part)], SizedSequenceTypes.ArrayOf(part, null)), SizedSequenceTypes.ArrayOf(part, null)),
            "(own and not own, _)" => (both(Every(part, own, other), any), pair),
            _ => (both(other, Between(h.Int, 5, 3)), pair),
        };

        Assert.Equal(expected, PatternAnalyzer.MatchesNothing(h.Built.Interner.Emitted, pattern, input));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, true)]
    public void AFlagsPartIsLeftToRunAndHidesNoOtherPart(bool nested, bool impossibleNumber, bool expected)
    {
        var fragments = new FlagsFragments();
        IMistType access = fragments.Access;
        var name = new MemberAccessExpression(
            HandBuiltModel.Node(), new TypeReferenceExpression(HandBuiltModel.Node(), access), "Read", access,
            member: new EnumMemberResult(new EnumMember("Read", false, HandBuiltModel.Literal(fragments.Integer, 1L)), access));
        var read = h.Compare(access, ComparisonKind.Equal, name);
        var neither = Every(access, read, new NegatedPattern(HandBuiltModel.Node(), access, read));
        IMistType pair = new TupleType([access, h.Int]);
        Pattern number = impossibleNumber ? Between(h.Int, 5, 3) : h.Compare(h.Int, ComparisonKind.Equal, 4);

        Assert.True(MatchedValues.IsEmpty(neither, access));
        Assert.Equal(expected, nested
            ? PatternAnalyzer.MatchesNothing(h.Built.Interner.Emitted, new TuplePattern(HandBuiltModel.Node(), [neither, number], pair, null, null), pair)
            : PatternAnalyzer.MatchesNothing(h.Built.Interner.Emitted, neither, access));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void AnImpossiblePropertyIsReportedAndSeparateReadsAreAdmitted(bool arm, bool separate)
    {
        var probe = HandBuiltModel.Class("Probe");
        var single = h.Built.Type("Single");
        var member = ReadOf("X", single, probe);

        PropertyPattern read(Pattern asked)
        {
            return new PropertyPattern(HandBuiltModel.Node(), probe, [new PropertySubpattern(HandBuiltModel.Node(), "X", asked, single, member)]);
        }

        Pattern pattern = separate
            ? Every(probe, read(Above(single, 5.0)), read(h.Compare(single, ComparisonKind.LessThan, 3.0)))
            : read(Between(single, 5.0, 3.0));

        Assert.Equal(separate ? [] : ["MIST0735"], Findings(arm, HandBuiltRefinements.Local(probe), pattern));
    }

    private static PropertyResult ReadOf(string name, IMistType type, ClassType owner)
    {
        return new PropertyResult(new Property(name, type, new MemberModifiers()) { DeclaringType = owner, Getter = new PropertyAccessor() }, owner, []);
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

    private static TypeParameter Constrained(TypeParameterConstraintKind kind)
    {
        var parameter = new TypeParameter("T", 0, new Scope(null), null);
        parameter.ConstraintsList.Add(new KeywordConstraint(kind));
        return parameter;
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