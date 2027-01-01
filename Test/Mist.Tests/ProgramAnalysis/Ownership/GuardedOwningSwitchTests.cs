using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.PatternFragments;
using static Mist.Tests.Helpers.StatementUsesFragments;

namespace Mist.Tests.ProgramAnalysis.Ownership;

[Trait("Tier", "2")]
public sealed class GuardedOwningSwitchTests
{
    private readonly PatternFragments p = new();
    private readonly UsesFragments u;
    private readonly UnionType union;

    public GuardedOwningSwitchTests()
    {
        u = p.U;
        union = new UnionType([u.Gauge, u.F.Int32]);
    }

    [Theory]
    [InlineData("local", "dynamic", true)]
    [InlineData("parameter", "dynamic", true)]
    [InlineData("temporary", "dynamic", true)]
    [InlineData("local", "false", true)]
    [InlineData("local", "true", false)]
    [InlineData("parameter", "true", false)]
    [InlineData("temporary", "true", false)]
    [InlineData("local", "compound true", false)]
    public void EachLaterArmsTestOrBindingFollowsGuardFailureReachability(string source, string guard, bool canFail)
    {
        var value = Value(source);
        var first = First(owned: true, guarded: true, guard);
        var second = Later(u.Gauge, 20);
        var third = Later(u.F.Int32, 30);
        var switched = Switch(value, u.F.Int32, first, second, third, Arm(Any(union), Number()));

        var found = Check(switched, source);
        var reports = OwnershipReports.Once(found.Uses.GroupBy(use => use.Step).SelectMany(group =>
            OwnershipReports.Of(group.Key, new StepRefusals([.. group.Select(use => use.Refusal)], []), found.View))).ToList();

        Assert.Empty(found.Rows);
        Assert.Equal(canFail ? [second.Pattern.Node, third.Pattern.Node] : [], reports.Select(report => report.At));
        Assert.All(reports, report =>
        {
            Assert.Same(ProgramAnalysisDiagnostics.UseAfterMove, report.Descriptor);
            Assert.Equal(new EnumValue("moved"), report.Args[1]);
            var origin = Assert.Single(report.Related);
            Assert.Equal(RelatedRole.Move, origin.Role);
            Assert.Equal(DiagnosticHelper.ResolveLocation(first.Node).Location, origin.Location);
            Assert.Same(value, Assert.Single(report.About));
        });
        Assert.All(found.Uses, refusal => Assert.Same(first, refusal.Refusal.MovedAt));
    }

    [Theory]
    [InlineData("dynamic", true)]
    [InlineData("false", true)]
    [InlineData("true", false)]
    public void AnOwningTestInsideAGuardedConjunctionFollowsGuardFailureReachability(string guard, bool canFail)
    {
        var value = Value("local");
        var guarded = First(owned: true, guarded: true, guard);
        var conjunction = new ConjunctionPattern(HandBuiltModel.Node(12), u.Gauge, [Test(u.Gauge), guarded.Pattern]);
        var first = new SwitchArm(guarded.Node, conjunction, guarded.Guard, guarded.Result);
        var second = Later(u.Gauge, 20);
        var third = Later(u.F.Int32, 30);
        var switched = Switch(value, u.F.Int32, first, second, third, Arm(Any(union), Number()));

        var found = Check(switched, "local");
        var reports = OwnershipReports.Once(found.Uses.GroupBy(use => use.Step).SelectMany(group =>
            OwnershipReports.Of(group.Key, new StepRefusals([.. group.Select(use => use.Refusal)], []), found.View))).ToList();

        Assert.Empty(found.Rows);
        Assert.Equal(canFail ? [second.Pattern.Node, third.Pattern.Node] : [], reports.Select(report => report.At));
        Assert.All(reports, report => Assert.Equal(DiagnosticHelper.ResolveLocation(first.Node).Location, Assert.Single(report.Related).Location));
        Assert.All(found.Uses, refusal => Assert.Same(first, refusal.Refusal.MovedAt));
    }

    [Fact]
    public void ATypeOnlyTestAndACatchAllBindingBothUseTheMovedScrutinee()
    {
        var test = new TypeTestPattern(HandBuiltModel.Node(20), u.Gauge, null);
        var binding = new CatchAllPattern(HandBuiltModel.Node(30), union, new LocalVariable("bound", union) { Ownership = OwnershipKind.Borrowed });
        var first = First(owned: true, guarded: true);
        var switched = Switch(Value("local"), u.F.Int32, first, Arm(test, Number()), Arm(binding, Number()));

        var found = Check(switched, "local");
        var reports = OwnershipReports.Once(found.Uses.GroupBy(use => use.Step).SelectMany(group =>
            OwnershipReports.Of(group.Key, new StepRefusals([.. group.Select(use => use.Refusal)], []), found.View))).ToList();

        Assert.Equal([test.Node, binding.Node], reports.Select(report => report.At));
        Assert.All(found.Uses, refusal => Assert.Same(first, refusal.Refusal.MovedAt));
    }

    [Theory]
    [InlineData(true, false, "dynamic")]
    [InlineData(false, true, "dynamic")]
    [InlineData(false, true, "true")]
    public void AnUnguardedMoveOrAGuardedLoanDoesNotTaintLaterArms(bool owned, bool guarded, string guard)
    {
        var switched = Switch(Value("local"), u.F.Int32, First(owned, guarded, guard), Later(u.Gauge, 20), Later(u.F.Int32, 30), Arm(Any(union), Number()));

        var found = Check(switched, "local");

        Assert.Empty(found.Uses);
        Assert.Empty(found.Rows);
    }

    [Theory]
    [InlineData("call", false)]
    [InlineData("new", false)]
    [InlineData("instance", false)]
    [InlineData("call", true)]
    public void APlainGuardedArmLeavesATemporaryForALaterTypeArm(string source, bool laterOwned)
    {
        var value = source switch
        {
            "new" => (Expression)UsesFragments.New(u.Gauge, null, []),
            "instance" => UsesFragments.Call(u.Method(u.F.Engine, "Make", u.Gauge, ThisTier.Frozen), UsesFragments.Ref(u.Local("maker", u.F.Engine))),
            _ => UsesFragments.Call(u.Static("Make", u.Gauge), null),
        };
        var held = new LocalVariable("held", u.Gauge);
        var check = UsesFragments.Call(u.Static("Check", p.Boolean, UsesFragments.Taking("frozen", u.Gauge)), null, UsesFragments.Ref(held));
        var later = new LocalVariable("later", u.Gauge);
        var first = Arm(Test(u.Gauge, held), Number(), check);
        var second = Arm(Test(u.Gauge, later, moves: laterOwned), Number());
        var switched = Switch(value, u.F.Int32, first, second);

        var found = Check(switched, "temporary");

        Assert.Empty(found.Uses);
        Assert.Empty(found.Rows);
        Assert.Equal(Holder.Owner, found.Annotation.Tiers[held]);
    }

    [Fact]
    public void SuccessivePlainGuardedArmsDoNotTaintTheNextArmOrDiscard()
    {
        var value = Make();
        var first = First(owned: false, guarded: true);
        var second = Arm(Test(u.Gauge, new LocalVariable("second", u.Gauge)), Number(), Guard());
        var switched = Switch(value, u.F.Int32, first, second, Arm(Any(union), Number()));

        var found = Check(switched, "temporary");

        Assert.Empty(found.Uses);
        Assert.Empty(found.Rows);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PlainArmsStillLendNamedStorageRatherThanTakingIt(bool field)
    {
        var owner = new LocalVariable("owner", u.Gauge) { Ownership = OwnershipKind.Owned };
        Expression value = field ? OwnedSlotFragments.Access(UsesFragments.Ref(owner), u.Inner) : UsesFragments.Ref(owner);
        var first = new LocalVariable("first", value.Type);
        var second = new LocalVariable("second", value.Type);
        var guard = UsesFragments.Call(u.Static("Check", p.Boolean, UsesFragments.Taking("frozen", value.Type)), null, UsesFragments.Ref(first));
        var switched = Switch(value, u.F.Int32, Arm(Test(value.Type, first), Number(), guard), Arm(Test(value.Type, second), Number()));

        var found = Walk(HandBuiltModel.Block(Declare(owner, UsesFragments.New(u.Gauge, null, [])), Run(switched)));

        Assert.Empty(found.Uses);
        Assert.Empty(found.Rows);
        Assert.Equal(Holder.Borrowed, found.Annotation.Tiers[first]);
        Assert.Equal(Holder.Borrowed, found.Annotation.Tiers[second]);
    }

    [Fact]
    public void AGuardThatActuallyConsumesThePlainBindingDoesNotRestoreItsScrutinee()
    {
        var value = Make();
        var held = new LocalVariable("held", u.Gauge);
        var consume = UsesFragments.Call(u.Static("Take", p.Boolean, UsesFragments.Taking("owned", u.Gauge)), null, UsesFragments.Ref(held));
        var first = Arm(Test(u.Gauge, held), Number(), consume);
        var switched = Switch(value, u.F.Int32, first, Later(u.Gauge, 20), Arm(Any(union), Number()));

        var found = Check(switched, "temporary");

        Assert.Empty(found.Rows);
        Assert.NotEmpty(found.Uses);
        Assert.All(found.Uses, refusal => Assert.Equal(new Place(value), refusal.Refusal.Moved));
    }

    [Fact]
    public void AnExplicitGuardedMoveIsNotRestoredByInterveningPlainArms()
    {
        var value = Make();
        var first = First(owned: true, guarded: true);
        var second = First(owned: false, guarded: true);
        var last = Later(u.Gauge, 20);
        var switched = Switch(value, u.F.Int32, first, second, last, Arm(Any(union), Number()));

        var found = Check(switched, "temporary");

        Assert.Contains(found.Uses, refusal => ReferenceEquals(last, refusal.Step.Node) && ReferenceEquals(first, refusal.Refusal.MovedAt));
    }

    [Theory]
    [InlineData("local", "dynamic")]
    [InlineData("parameter", "dynamic")]
    [InlineData("temporary", "dynamic")]
    [InlineData("local", "true")]
    [InlineData("temporary", "true")]
    public void ADiscardAfterAGuardedMoveDoesNotUseTheScrutinee(string source, string guard)
    {
        var switched = Switch(Value(source), u.F.Int32, First(owned: true, guarded: true, guard), Arm(Any(union), Number()));

        var found = Check(switched, source);

        Assert.Empty(found.Uses);
        Assert.Empty(found.Rows);
    }

    [Theory]
    [InlineData("dynamic")]
    [InlineData("true")]
    public void TheLastArmMayBeTheGuardedOwningArm(string guard)
    {
        var switched = Switch(Value("local"), u.F.Int32, Later(u.F.Int32, 5), First(owned: true, guarded: true, guard));

        var found = Check(switched, "local");

        Assert.Empty(found.Uses);
        Assert.Empty(found.Rows);
    }

    [Theory]
    [InlineData("dynamic", true, true)]
    [InlineData("false", true, true)]
    [InlineData("true", true, false)]
    [InlineData("dynamic", false, true)]
    [InlineData("false", false, true)]
    [InlineData("true", false, false)]
    public void ADiscardArmsGuardOrResultReadFollowsGuardFailureReachability(string guard, bool inGuard, bool canFail)
    {
        var value = (LocalReferenceExpression)Value("local");
        var first = First(owned: true, guarded: true, guard);
        var read = new LocalReferenceExpression(HandBuiltModel.Node(25), value.Local);
        var later = inGuard
            ? Arm(Any(union), Number(), p.Is(read, Test(u.Gauge)))
            : Arm(Any(union), UsesFragments.Call(u.Static("Size", u.F.Int32, UsesFragments.Taking("frozen", union)), null, read));
        var switched = Switch(value, u.F.Int32, first, later, Arm(Any(union), Number()));

        var found = Check(switched, "local");
        Assert.Empty(found.Rows);
        if(!canFail)
        {
            Assert.Empty(found.Uses);
            return;
        }

        var refused = Assert.Single(found.Uses);
        var reported = Assert.Single(OwnershipReports.Of(refused.Step, new StepRefusals([refused.Refusal], []), found.View));

        Assert.Same(read, refused.Refusal.Use.At);
        Assert.Same(first, refused.Refusal.MovedAt);
        Assert.Same(read.Node, reported.At);
        Assert.Same(ProgramAnalysisDiagnostics.UseAfterMove, reported.Descriptor);
        var origin = Assert.Single(reported.Related);
        Assert.Equal(RelatedRole.Move, origin.Role);
        Assert.Equal(DiagnosticHelper.ResolveLocation(first.Node).Location, origin.Location);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AFailedConjoinedOwningTestMayHaveMovedTheValueInElseAndAfterIf(bool inElse)
    {
        var value = (LocalReferenceExpression)Value("local");
        var pattern = Test(u.Gauge, new LocalVariable("held", u.Gauge) { Ownership = OwnershipKind.Owned }, moves: true);
        var condition = p.And(p.Is(value, pattern), Guard());
        var read = p.Is(new LocalReferenceExpression(HandBuiltModel.Node(40), value.Local), Test(u.Gauge));
        var branch = new IfStatement(condition, HandBuiltModel.Block(), inElse ? HandBuiltModel.Block(Run(read)) : null, conditionBinds: true);
        var declared = Declare(value.Local, Make());
        var body = inElse ? HandBuiltModel.Block(declared, branch) : HandBuiltModel.Block(declared, branch, Run(read));

        var found = Walk(body);
        var refusal = Assert.Single(found.Uses).Refusal;

        Assert.Same(read.Scrutinee, refusal.Use.At);
        Assert.Equal(new Place(value.Local), refusal.Moved);
    }

    private BodyFindings Check(SwitchExpression switched, string source)
    {
        var local = (switched.Scrutinee as LocalReferenceExpression)?.Local;
        var body = source == "local" ? HandBuiltModel.Block(Declare(local!, Make()), Run(switched)) : HandBuiltModel.Block(Run(switched));

        return Walk(body, source == "parameter" ? [local!] : []);
    }

    private BodyFindings Walk(Block body, params LocalVariable[] parameters)
    {
        var view = u.View(body);

        return BodyCheck.Check(new FlowGraphs(), new CheckedBody(body, [body], Holder.Owner) { Body = body, Parameters = [.. parameters] }, view.Signatures, view.Clones);
    }

    private Expression Value(string source)
    {
        return source == "temporary" ? Make() : UsesFragments.Ref(new LocalVariable("value", union)
        {
            Ownership = OwnershipKind.Owned,
            Parameter = source == "parameter" ? UsesFragments.Taking("owned", union) : null,
        });
    }

    private InvocationExpression Make()
    {
        return UsesFragments.Call(u.Static("Make", union), null);
    }

    private Expression Guard()
    {
        return UsesFragments.Ref(new LocalVariable("guard", p.Boolean));
    }

    private SwitchArm First(bool owned, bool guarded, string guard = "dynamic")
    {
        var name = new LocalVariable("held", u.Gauge) { Ownership = owned ? OwnershipKind.Owned : OwnershipKind.Borrowed };
        var pattern = new TypeTestPattern(HandBuiltModel.Node(11), u.Gauge, name) { MovesScrutinee = owned };

        var condition = guard switch
        {
            "true" => HandBuiltModel.Literal(p.Boolean, true),
            "false" => HandBuiltModel.Literal(p.Boolean, false),
            "compound true" => p.Or(HandBuiltModel.Literal(p.Boolean, true), Guard()),
            _ => Guard(),
        };

        return new SwitchArm(HandBuiltModel.Node(10), pattern, guarded ? condition : null, Number());
    }

    private SwitchArm Later(IMistType type, int offset)
    {
        var name = new LocalVariable("later", type) { Ownership = OwnershipKind.Borrowed };
        var pattern = new TypeTestPattern(HandBuiltModel.Node(offset), type, name);

        return new SwitchArm(HandBuiltModel.Node(offset), pattern, null, Number());
    }

    private LiteralExpression Number()
    {
        return HandBuiltModel.Literal(u.F.Int32, 1L);
    }
}