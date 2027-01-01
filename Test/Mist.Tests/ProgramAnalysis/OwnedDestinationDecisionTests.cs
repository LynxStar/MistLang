using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LendFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class OwnedDestinationDecisionTests
{
    private readonly UsesFragments f = new();

    [Theory]
    [InlineData("owned", false, true)]
    [InlineData("owned", true, false)]
    [InlineData("borrowed", false, false)]
    public void AChainArgumentIsJudgedByTheParameterItFills(string tier, bool extra, bool refused)
    {
        var box = f.F.Engine;
        var ext = Parameter("ext", box, Tier("borrowed"));
        var inner = new Parameter("inner", box, Tier(tier));
        var target = new Constructor(f.Gauge.Name, f.Gauge, [inner], default) { DeclaringType = f.Gauge };
        var body = HandBuiltModel.Block();
        var chain = new Constructor(f.Gauge.Name, f.Gauge, [ext.Parameter!], default)
        {
            DeclaringType = f.Gauge,
            ChainKind = ConstructorChainKind.This,
            ChainedConstructor = target,
            Body = body,
        };
        if(extra)
        {
            chain.ChainArgumentsList.Add(Fresh(box));
        }

        chain.ChainArgumentsList.Add(Ref(ext, 37));
        var findings = Analyze(chain);

        if(refused)
        {
            AssertLeaseMove(Assert.Single(findings), "to parameter 'inner'");
        }
        else
        {
            Assert.Empty(findings);
        }
    }

    [Theory]
    [InlineData("unmarked")]
    [InlineData("local")]
    [InlineData("pure")]
    public void AStoreIntoAnOwningFieldIsJudgedUnderAnyPurityPromise(string promise)
    {
        var box = f.F.Engine;
        var value = Parameter("ext", box, Tier("borrowed"));
        var field = new FieldReferenceExpression(HandBuiltModel.Node(), f.Inner);
        var body = HandBuiltModel.Block(Run(Store(field, Ref(value, 37))));
        var method = new Method("Keep", f.F.Int32, [value.Parameter!], new MemberModifiers
        {
            IsLocal = promise == "local",
            IsPure = promise == "pure",
        })
        {
            DeclaringType = f.Gauge,
            DeclaredThisTier = ThisTier.Borrowed,
            Body = body,
        };

        AssertLeaseMove(Assert.Single(Analyze(method)), "in 'Inner'");
    }

    [Theory]
    [InlineData("bare")]
    [InlineData("implicit-conversion")]
    [InlineData("cast")]
    [InlineData("as")]
    public void ATransparentConversionPreservesTheBorrowedHolderAtAnOwnedArgument(string wrapper)
    {
        var box = f.F.Engine;
        var source = Parameter("ext", box, Tier("borrowed"));
        var read = Ref(source, 37);
        Expression operand = wrapper switch
        {
            "implicit-conversion" => new ImplicitConversionExpression(read.Node, read, box, []),
            "cast" => new CastExpression(read.Node, read, box, [], box),
            "as" => new AsExpression(read.Node, read, box, AsConversionKind.Identity, null, box),
            _ => read,
        };
        var take = f.Static("Take", f.F.Int32, new Parameter("inner", box, Tier("owned")));
        var body = HandBuiltModel.Block(Run(Call(take, null, 0, operand)));
        var method = new Method("Keep", f.F.Int32, [source.Parameter!], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = f.Gauge,
            Body = body,
        };

        AssertLeaseMove(Assert.Single(Analyze(method)), "to parameter 'inner'");
    }

    [Fact]
    public void ATupleValueRefusesMovingALeaseIntoAnOwningTuple()
    {
        var box = f.F.Engine;
        var ext = Parameter("ext", box, Tier("frozen"));
        var pair = new TupleType([box, box]);
        var target = new LocalVariable("pair", pair) { Ownership = OwnershipKind.Owned };
        var lease = Ref(ext, 37);
        var values = new TupleLiteralExpression(HandBuiltModel.Node(), [Fresh(box), lease], [null, null], pair);
        var assignment = new AssignmentExpression(HandBuiltModel.Node(), Ref(target), values, pair);
        var initial = new TupleLiteralExpression(HandBuiltModel.Node(), [Fresh(box), Fresh(box)], [null, null], pair);
        var body = HandBuiltModel.Block(Declare(target, initial), Run(assignment));
        var method = new Method("Keep", f.F.Int32, [ext.Parameter!], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = f.Gauge,
            Body = body,
        };

        var checkedBody = new CheckedBody(method, [body], Holder.Owner) { Body = body, Parameters = [ext] };
        var findings = BodyCheck.Check(new FlowGraphs(), checkedBody, Signatures.Empty, new CloneDerivation([.. f.F.Types, f.Gauge]));
        var refusal = Assert.Single(findings.Uses);
        var step = new FlowStep(FlowStepKind.Evaluate, assignment);
        var replacements = UsesTable.Of(step, findings.View).SelectMany(call => call.Uses)
            .Where(use => use.Action == UseAction.Replace).Select(use => use.Place);

        Assert.Empty(findings.Rows);
        Assert.Equal((new Place(ext), UseAction.Move, Holder.Frozen), (refusal.Refusal.Use.Place, refusal.Refusal.Use.Action, refusal.Refusal.Use.Holder));
        Assert.Same(lease, refusal.Refusal.Use.At);
        Assert.Multiple(
            () => Assert.Equal(new FlowStep(FlowStepKind.Evaluate, values), refusal.Step),
            () => Assert.Equal([new Place(target)], replacements));
    }

    [Theory]
    [InlineData("frozen")]
    [InlineData("readonly ref")]
    public void ReplacingAnOwningFieldThroughAReadingLeaseReportsAtTheTarget(string tier)
    {
        var rack = Parameter("rack", f.Gauge, Tier(tier));
        var target = Access(Ref(rack), f.Inner, 37);
        var fresh = Fresh(f.F.Engine);
        var assignment = Store(target, fresh);
        var method = new Method("Keep", f.F.Void, [rack.Parameter!], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = f.Gauge,
            Body = HandBuiltModel.Block(Run(assignment)),
        };

        var diagnostic = Assert.Single(Analyze(method));

        Assert.Equal("MIST0570", diagnostic.Number.Value);
        Assert.Equal(38, diagnostic.Position().Start.Column);
        Assert.Equal($"Cannot replace 'rack.Inner': it is reached through 'rack', and a {tier} lease lends its value only to be read.", diagnostic.Message);
    }

    [Fact]
    public void StoringATupleMovesBothSourcesBeforeReplacingTheTupleSlot()
    {
        var box = f.F.Engine;
        var first = new LocalVariable("first", box) { Ownership = OwnershipKind.Owned };
        var second = new LocalVariable("second", box) { Ownership = OwnershipKind.Owned };
        var pair = new TupleType([box, box]);
        var target = new LocalVariable("pair", pair) { Ownership = OwnershipKind.Owned };
        var values = new TupleLiteralExpression(HandBuiltModel.Node(), [Ref(second), Ref(first)], [null, null], pair);
        var assignment = new AssignmentExpression(HandBuiltModel.Node(), Ref(target), values, pair);
        var store = Run(assignment);
        var initial = new TupleLiteralExpression(HandBuiltModel.Node(), [Fresh(box), Fresh(box)], [null, null], pair);
        var body = HandBuiltModel.Block(Declare(first, Fresh(box)), Declare(second, Fresh(box)), Declare(target, initial), store);
        var method = new Method("StorePair", f.F.Int32, [], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Gauge, Body = body };
        var findings = BodyCheck.Check(new FlowGraphs(), new CheckedBody(method, [body], Holder.Owner) { Body = body }, Signatures.Empty,
            new CloneDerivation([.. f.F.Types, f.Gauge, box]));
        var graph = FlowGraphBuilder.Build(body);
        var walk = new OwnershipWalk(step => UsesTable.Of(step, findings.View));
        var flow = FlowSolution<OwnershipState>.Solve(graph, walk, OwnershipState.Empty);
        var firstSlot = new Place(first);
        var secondSlot = new Place(second);

        Assert.Empty(findings.Uses);
        Assert.Empty(findings.Rows);
        Assert.Empty(findings.Proved.Reads);
        var sourceMoves = UsesTable.Of(new FlowStep(FlowStepKind.Evaluate, values), findings.View).SelectMany(call => call.Uses);
        Assert.Equal([(new Place(second), UseAction.Move), (new Place(first), UseAction.Move)], sourceMoves.Select(use => (use.Place, use.Action)));

        flow.Replay((entering, step) =>
        {
            _ = walk.Judge(entering, step);

            if(ReferenceEquals(step.Node, assignment))
            {
                _ = Assert.Contains(firstSlot, entering.Moved);
                _ = Assert.Contains(secondSlot, entering.Moved);
                var stores = UsesTable.Of(step, findings.View).SelectMany(call => call.Uses).ToArray();
                Assert.Equal([new Place(target)], stores.Where(use => use.Action == UseAction.Replace).Select(use => use.Place));
            }
        });
    }

    private IReadOnlyList<Diagnostic> Analyze(Method member)
    {
        return f.F.Model.Analyze(new OwnershipCheckAnalyzer(), member.Body!, [.. f.F.Types, f.Gauge], f.Gauge, member);
    }

    private static void AssertLeaseMove(Diagnostic diagnostic, string destination)
    {
        Assert.Equal("MIST0508", diagnostic.Number.Value);
        Assert.Equal(38, diagnostic.Position().Start.Column);
        Assert.Contains(destination, diagnostic.Message, StringComparison.Ordinal);
    }
}