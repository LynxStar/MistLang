using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltModel;

namespace Mist.Tests.ProgramAnalysis.Ownership;

[Trait("Tier", "2")]
public sealed class UsesTableFreshRootDecisionTests
{
    private readonly NestedFragments n = new();

    [Theory]
    [InlineData("local function")]
    [InlineData("async block")]
    public void AReturnInANestedBodyIsThatBodysOwnSoItNeitherSpoilsNorIsReportedForTheEnclosingClone(string nested)
    {
        var s = new SignatureFragments();
        var type = s.Typed(OwnedSlotFragments.Class("Cache", default));
        var shared = OwnedSlotFragments.Hold(type, "Shared", type);
        var line = 20;
        (BodyFindings Findings, Method Clone) check(Expression returned)
        {
            var kept = Block(new ReturnStatement(new FieldReferenceExpression(Node(line++), shared), type));
            Statement inner = nested == "local function"
                ? new LocalFunctionStatement(new Method("Pick", type, [], default) { Body = kept }, [])
                : new ExpressionStatement(new AsyncBlockExpression(Node(line++), kept, s.U.Pending, isValueTask: false));
            var clone = s.Method(type, "Clone", type, Block(inner, new ReturnStatement(returned, type)));

            return (BodyCheck.Check(new FlowGraphs(), SignaturePass.BodyOf(clone, null, MemberSignature.Nothing), Signatures.Empty, s.Clones()), clone);
        }

        var (made, fresh) = check(new NewExpression(Node(line++), type, [], null, [], []));
        var leaked = new FieldReferenceExpression(Node(line++), shared);
        var (kept, stale) = check(leaked);
        var refused = Assert.Single(OwnershipReports.CloneReturns(stale, kept.UnfreshReturns, kept.View));

        Assert.Equal((true, 0), (made.Proved.ReturnsFresh, made.UnfreshReturns.Length));
        Assert.Empty(OwnershipReports.CloneReturns(fresh, made.UnfreshReturns, made.View));
        Assert.Equal((false, leaked), (kept.Proved.ReturnsFresh, Assert.Single(kept.UnfreshReturns)));
        Assert.Equal(("MIST0543", leaked.Node), (refused.Descriptor.Number.Value, refused.At));
    }

    [Fact]
    public void AChainWhoseTargetDidNotBindStillEndsTheTemporaryItsArgumentMadeOnceAndRunsNoCall()
    {
        var u = n.U;
        var made = UsesFragments.New(u.F.Engine, null, []);
        var block = Block();
        var chaining = new Constructor("Gauge", u.Gauge, [], default) { DeclaringType = u.Gauge, ChainKind = ConstructorChainKind.Base };
        chaining.ChainArgumentsList.Add(made);
        var view = n.View(made, block) with { Body = block };

        var findings = BodyCheck.Check(new FlowGraphs(), new CheckedBody(chaining, [made, block], Holder.Borrowed) { Body = block }, view.Signatures, view.Clones);

        Assert.Empty(UsesFragments.Uses(UsesTable.Of(new FlowStep(FlowStepKind.End, made), view)));
        Assert.Equal(["tmp:End"], UsesFragments.Uses(UsesTable.Chained(chaining, view)));
        Assert.Equal((0, 0), (findings.Uses.Length, findings.Rows.Length));
    }

    [Fact]
    public void AChainArgumentThatLendsAFieldOfATemporaryEndsWhatTheSameArgumentOfAnOrdinaryCallEndsAndNoFieldOfIt()
    {
        var u = n.U;
        var look = n.Static("Look", u.F.Int32, MemberSignature.Nothing, UsesFragments.Taking("frozen", u.F.Engine));
        Expression lent()
        {
            return OwnedSlotFragments.Access(UsesFragments.New(u.Gauge, null, []), u.Inner);
        }

        var passed = lent();
        var block = Block();
        var chaining = new Constructor("Gauge", u.Gauge, [], default)
        {
            DeclaringType = u.Gauge,
            ChainKind = ConstructorChainKind.This,
            ChainedConstructor = new Constructor("Gauge", u.Gauge, [UsesFragments.Taking("frozen", u.F.Engine)], default) { DeclaringType = u.Gauge },
            ChainParameterTypes = [u.F.Engine],
        };
        chaining.ChainArgumentsList.Add(passed);
        var view = n.View(passed, block) with { Body = block };
        var called = NestedFragments.Run(UsesFragments.Call(look, null, lent()));
        var ordinary = Block(called);

        string[] ends(params string[] uses)
        {
            return [.. uses.Where(use => use.EndsWith($":{UseAction.End}", StringComparison.Ordinal))];
        }

        var rooted = UsesFragments.Uses(UsesTable.Of(new FlowStep(FlowStepKind.End, passed), view));
        var chained = UsesFragments.Uses(UsesTable.Chained(chaining, view));
        var statement = UsesFragments.Uses(UsesTable.Of(new FlowStep(FlowStepKind.End, called), n.View(ordinary) with { Body = ordinary }));

        Assert.Equal(["tmp:End"], ends(statement));
        Assert.Equal(ends(statement), ends([.. rooted, .. chained]));
        Assert.Equal(["tmp.Inner:Freeze"], chained);
    }
}