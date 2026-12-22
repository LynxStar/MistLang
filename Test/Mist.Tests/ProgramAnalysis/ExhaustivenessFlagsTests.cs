using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

public sealed class ExhaustivenessFlagsTests
{
    private readonly HandBuiltModel model = new();
    private readonly EnumType access;
    private readonly EnumType share;
    private readonly EnumType day;
    private readonly IMistType boolean;
    private readonly IMistType text;
    private readonly IMistType nothing;

    public ExhaustivenessFlagsTests()
    {
        access = Enum("Access", isFlags: true, "Read", "Write", "Both");
        share = Enum("Share", isFlags: true, "None", "Delete");
        day = Enum("Day", isFlags: false, "Read", "Write", "Both");
        boolean = model.Type("Boolean");
        text = model.Type("String");
        nothing = model.Type("Void");
    }

    [Fact]
    [Trait("Tier", "1")]
    public void EveryMemberLeavesTheRestMissing()
    {
        AssertMissing(["_"], [access], access, Members(access));
        AssertMissing(["Write", "Both", "_"], [access], access, [Is(access, "Read")]);
    }

    [Fact]
    [Trait("Tier", "1")]
    public void EveryMemberCompletesAnEnumThatIsNotFlags()
    {
        Assert.Null(ExhaustivenessAnalyzer.Finding(Switch(day, Members(day))));
        AssertMissing(["Write", "Both"], [], day, [Is(day, "Read")]);
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AnArmThatTakesEveryValueCompletesIt()
    {
        Pattern[] whole =
        [
            Any(access),
            new CatchAllPattern(HandBuiltModel.Node(), access, new LocalVariable("rest", access)),
            Test(access),
            new NegatedPattern(HandBuiltModel.Node(), access, Is(access, "Read")),
        ];

        Assert.All(whole, arm => Assert.Null(ExhaustivenessAnalyzer.Finding(Switch(access, [Is(access, "Read"), arm]))));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AGuardedCatchAllDoesNotCompleteIt()
    {
        var switched = Switch(access, Members(access));
        var guarded = new SwitchArm(HandBuiltModel.Node(), Any(access), HandBuiltModel.Literal(boolean, true), HandBuiltModel.Literal(text, "result"));

        Assert.Equal(["_"], ExhaustivenessAnalyzer.Missing(new SwitchExpression(switched.Node, switched.Scrutinee, [.. switched.Arms, guarded], text)));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AnOptionalOrAUnionIsJudgedByItsFlagsConstituent()
    {
        var optional = model.Interner.GetOrCreateUnionType([access, nothing]);
        var union = model.Interner.GetOrCreateUnionType([access, text]);
        var ordinary = model.Interner.GetOrCreateUnionType([day, nothing]);

        AssertMissing(["_"], [access], optional, [.. Members(access), Absent()]);
        AssertMissing(["_", "void"], [access], optional, Members(access));
        AssertMissing(["_"], [access], union, [.. Members(access), Test(text)]);
        AssertMissing(["_"], [access], union, [Test(text)]);
        Assert.Null(ExhaustivenessAnalyzer.Finding(Switch(optional, [Is(access, "Read"), Test(access), Absent()])));
        Assert.Null(ExhaustivenessAnalyzer.Finding(Switch(ordinary, [.. Members(day), Absent()])));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void ATupleElementIsJudgedByItself()
    {
        var pair = model.Interner.GetOrCreateTupleType([access, boolean]);
        var both = model.Interner.GetOrCreateTupleType([access, share]);
        var optional = model.Interner.GetOrCreateUnionType([access, nothing]);
        var held = model.Interner.GetOrCreateTupleType([optional, boolean]);
        var union = model.Interner.GetOrCreateUnionType([pair, text]);
        Pattern[] listed = [.. Members(access).Select(member => Tuple(pair, member, Any(boolean)))];

        AssertMissing(["(_, _)"], [access], pair, listed);
        AssertMissing(["(_, _)"], [access], union, [.. listed, Test(text)]);
        AssertMissing(["(_, _)"], [access], held, [.. Members(access).Append(Absent()).Select(arm => Tuple(held, arm, Any(boolean)))]);
        AssertMissing(["(Read, Delete)", "(Read, _)", "(_, _)", "(Write, _)", "(Both, _)"], [access, share], both, [Tuple(both, Is(access, "Read"), Is(share, "None"))]);
        Assert.Null(ExhaustivenessAnalyzer.Finding(Switch(pair, [Tuple(pair, Any(access), Any(boolean))])));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void ATupleWhoseFlagsElementIsTakenWholeIsMissingOnlyItsOtherElement()
    {
        var pair = model.Interner.GetOrCreateTupleType([access, boolean]);
        var yes = new ComparisonPattern(HandBuiltModel.Node(), boolean, ComparisonKind.Equal, HandBuiltModel.Literal(boolean, true));

        Assert.All(ExhaustivenessAnalyzer.Witnesses(Switch(pair, [Tuple(pair, Test(access), yes)]))!, witness => Assert.Empty(witness.Combined));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void TheRestIsNamedHoweverManyMembersAreMissing()
    {
        var many = Enum("Many", isFlags: true, [.. Enumerable.Range(0, 20).Select(i => $"M{i}")]);

        Assert.Equal("_", ExhaustivenessAnalyzer.Missing(Switch(many, [Is(many, "M0")]))![^1]);
    }

    [Fact]
    [Trait("Tier", "1")]
    public void ARefinementThatNamesItsMembersHasNoRest()
    {
        var named = HandBuiltRefinements.RefinePattern(access, new DisjunctionPattern(HandBuiltModel.Node(), access, Members(access)), "Named");
        var excluding = HandBuiltRefinements.RefinePattern(access, new NegatedPattern(HandBuiltModel.Node(), access, Is(access, "Both")), "Excluding");

        foreach(var refined in new IMistType[] { named, model.Interner.GetOrCreateUnionType([named, nothing]) })
        {
            Assert.Null(ExhaustivenessAnalyzer.Finding(Switch(refined, [.. Members(access), Absent()])));
        }

        AssertMissing(["_"], [access], excluding, Members(access));
        AssertMissing(["_"], [access], model.Interner.GetOrCreateUnionType([excluding, nothing]), [.. Members(access), Absent()]);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void TheWarningSaysThatMembersCanBeCombined()
    {
        var finding = Assert.Single(model.Analyze(new ExhaustivenessAnalyzer(), Switch(access, Members(access))));
        var ordinary = Assert.Single(model.Analyze(new ExhaustivenessAnalyzer(), Switch(day, [Is(day, "Read")])));

        Assert.Equal(DiagnosticSeverity.Warning, finding.Severity);
        Assert.Contains("Missing cases: _. Members of 'Access' can be combined", finding.Message, StringComparison.Ordinal);
        Assert.EndsWith("Missing cases: Write, Both", ordinary.Message, StringComparison.Ordinal);
    }

    private static void AssertMissing(string[] missing, EnumType[] combined, IMistType scrutinee, Pattern[] arms)
    {
        var witnesses = ExhaustivenessAnalyzer.Witnesses(Switch(scrutinee, arms))!;

        Assert.Equal(missing.Order(StringComparer.Ordinal), witnesses.Select(witness => witness.Text).Order(StringComparer.Ordinal));
        Assert.Equal(combined.ToHashSet(), witnesses.SelectMany(witness => witness.Combined).ToHashSet());
    }

    private EnumType Enum(string name, bool isFlags, params string[] members)
    {
        var type = HandBuiltModel.Enum(name, model.Type("Int32"));
        type.IsFlags = isFlags;
        type.MembersList.AddRange(members.Select(member => new EnumMember(member, false, null)));
        return type;
    }

    private static Pattern[] Members(EnumType type)
    {
        return [.. type.MembersList.Select(member => Is(type, member.Name))];
    }

    private static ComparisonPattern Is(EnumType type, string member)
    {
        return new ComparisonPattern(HandBuiltModel.Node(), type, ComparisonKind.Equal,
            new MemberAccessExpression(HandBuiltModel.Node(), HandBuiltModel.Literal(type), member, type));
    }

    private static TypeTestPattern Test(IMistType type)
    {
        return new TypeTestPattern(HandBuiltModel.Node(), type, null, type);
    }

    private TypeTestPattern Absent()
    {
        return new TypeTestPattern(HandBuiltModel.Node(), nothing, null) { TestsAbsence = true };
    }

    private static CatchAllPattern Any(IMistType type)
    {
        return new CatchAllPattern(HandBuiltModel.Node(), type, null);
    }

    private static TuplePattern Tuple(IMistType type, params Pattern[] elements)
    {
        return new TuplePattern(HandBuiltModel.Node(), elements, type, null, null);
    }

    private static SwitchExpression Switch(IMistType scrutinee, Pattern[] arms)
    {
        var result = HandBuiltModel.Literal(scrutinee, "result");

        return new SwitchExpression(HandBuiltModel.Node(), HandBuiltModel.Literal(scrutinee),
            [.. arms.Select(arm => new SwitchArm(HandBuiltModel.Node(), arm, null, result))], scrutinee);
    }
}