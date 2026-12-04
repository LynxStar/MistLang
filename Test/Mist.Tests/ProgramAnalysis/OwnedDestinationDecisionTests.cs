using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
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
    public void EachOwningTargetOfATupleAssignmentIsJudgedAgainstItsOwnElement()
    {
        var box = f.F.Engine;
        var ext = Parameter("ext", box, Tier("frozen"));
        var first = new LocalVariable("first", box) { Ownership = OwnershipKind.Owned };
        var second = new LocalVariable("second", box) { Ownership = OwnershipKind.Owned };
        var pair = new TupleType([box, box]);
        var targets = new TupleLiteralExpression(HandBuiltModel.Node(), [Ref(first), Ref(second)], [null, null], pair);
        var lease = Ref(ext, 37);
        var values = new TupleLiteralExpression(HandBuiltModel.Node(), [Fresh(box), lease], [null, null], pair);
        var assignment = new AssignmentExpression(HandBuiltModel.Node(), targets, values, pair);
        var body = HandBuiltModel.Block(Declare(first, Fresh(box)), Declare(second, Fresh(box)), Run(assignment));
        var method = new Method("Keep", f.F.Int32, [ext.Parameter!], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = f.Gauge,
            Body = body,
        };

        var checkedBody = new CheckedBody(method, [body], Holder.Owner) { Body = body, Parameters = [ext] };
        var findings = BodyCheck.Check(checkedBody, Signatures.Empty, new CloneDerivation([.. f.F.Types, f.Gauge]));
        var refusal = Assert.Single(findings.Uses);
        var step = new FlowStep(FlowStepKind.Evaluate, assignment);
        var replacements = UsesTable.Of(step, findings.View).SelectMany(call => call.Uses)
            .Where(use => use.Action == UseAction.Replace).Select(use => use.Place);

        Assert.Empty(findings.Rows);
        Assert.Equal((new Place(ext), UseAction.Move, Holder.Frozen), (refusal.Refusal.Use.Place, refusal.Refusal.Use.Action, refusal.Refusal.Use.Holder));
        Assert.Same(lease, refusal.Refusal.Use.At);
        Assert.Multiple(
            () => Assert.Equal(new FlowStep(FlowStepKind.Evaluate, values), refusal.Step),
            () => Assert.Equal([new Place(first), new Place(second)], replacements));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TakingATupleAssignmentResultRefusesTheFirstMoveFromItsSlot(bool deconstruct)
    {
        var box = f.F.Engine;
        var slot = new LocalVariable("slot", box) { Ownership = OwnershipKind.Owned };
        var pair = new TupleType([box, box]);
        var targets = new TupleLiteralExpression(HandBuiltModel.Node(), [Ref(slot), Ref(slot)], [null, null], pair);
        var values = new TupleLiteralExpression(HandBuiltModel.Node(), [Fresh(box), Fresh(box)], [null, null], pair);
        var assignment = new AssignmentExpression(HandBuiltModel.Node(), targets, values, pair);
        Statement take = deconstruct
            ? new TupleDeconstructionStatement([new LocalVariable("first", box), new LocalVariable("second", box)], assignment)
            : Declare(new LocalVariable("pair", pair) { Ownership = OwnershipKind.Owned }, assignment);
        var body = HandBuiltModel.Block(Declare(slot, Fresh(box)), take);
        var method = new Method("Keep", f.F.Int32, [], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Gauge, Body = body };
        var findings = BodyCheck.Check(new CheckedBody(method, [body], Holder.Owner) { Body = body }, Signatures.Empty,
            new CloneDerivation([.. f.F.Types, f.Gauge]));

        Assert.Empty(findings.Rows);
        var refusal = Assert.Single(findings.Uses);
        Assert.Same(take, refusal.Step.Node);
        Assert.Equal(new Place(slot), Assert.IsType<SlotRead>(refusal.Refusal.Use.Place.Root).Source);
        Assert.Equal(UseAction.Move, refusal.Refusal.Use.Action);
        Assert.Same(assignment, refusal.Refusal.Use.At);
    }

    [Theory]
    [InlineData("owned", true)]
    [InlineData("inferred", true)]
    [InlineData("deconstructed", true)]
    [InlineData("owned", false)]
    [InlineData("inferred", false)]
    [InlineData("deconstructed", false)]
    public void TakingASelectedAssignmentResultRefusesDistinctAndRepeatedTargets(string binding, bool repeated)
    {
        var box = f.F.Engine;
        var a = new LocalVariable("a", box) { Ownership = OwnershipKind.Owned };
        var b = new LocalVariable("b", box) { Ownership = OwnershipKind.Owned };
        var pair = new TupleType([box, box]);
        var input = f.F.Int32;
        var one = HandBuiltModel.Literal(input, 1L);
        var test = new ComparisonPattern(HandBuiltModel.Node(), input, ComparisonKind.Equal, one);
        var fallback = new CatchAllPattern(HandBuiltModel.Node(), input, null);
        var pick = Parameter("pick", input, default);
        var choice = new SwitchExpression(HandBuiltModel.Node(), Ref(pick),
        [
            new SwitchArm(HandBuiltModel.Node(), test, null, assign(a, b)),
            new SwitchArm(HandBuiltModel.Node(), fallback, null, repeated ? assign(a, a) : assign(b, a)),
        ], pair);
        var result = new LocalVariable("pair", pair)
        {
            Ownership = binding == "owned" ? OwnershipKind.Owned : default,
            InfersOwnership = binding == "inferred",
        };
        Statement take = binding == "deconstructed"
            ? new TupleDeconstructionStatement([new LocalVariable("first", box), new LocalVariable("second", box)], choice)
            : Declare(result, choice);
        var body = HandBuiltModel.Block(Declare(a, Fresh(box)), Declare(b, Fresh(box)), take);
        var method = new Method("Keep", f.F.Int32, [pick.Parameter!], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = f.Gauge,
            Body = body,
        };
        var findings = BodyCheck.Check(new CheckedBody(method, [body], Holder.Owner) { Body = body, Parameters = [pick] }, Signatures.Empty,
            new CloneDerivation([.. f.F.Types, f.Gauge]));

        Assert.Empty(findings.Rows);
        Assert.Equal([new Place(a), new Place(b)], findings.Uses.Select(found => Assert.IsType<SlotRead>(found.Refusal.Use.Place.Root).Source));
        Assert.All(findings.Uses, found =>
        {
            Assert.Same(take, found.Step.Node);
            Assert.Same(choice, found.Refusal.Use.At);
            Assert.Equal(UseAction.Move, found.Refusal.Use.Action);
        });

        AssignmentExpression assign(LocalVariable first, LocalVariable second)
        {
            var targets = new TupleLiteralExpression(HandBuiltModel.Node(), [Ref(first), Ref(second)], [null, null], pair);
            var values = new TupleLiteralExpression(HandBuiltModel.Node(), [Fresh(box), Fresh(box)], [null, null], pair);
            return new AssignmentExpression(HandBuiltModel.Node(), targets, values, pair);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TakingAPlainAssignmentResultIsRefusedAtTheOperand(bool selected)
    {
        var box = f.F.Engine;
        var slot = new LocalVariable("slot", box) { Ownership = OwnershipKind.Owned };
        Expression operand = Store(Ref(slot), Fresh(box));
        if(selected)
        {
            var value = HandBuiltModel.Literal(f.F.Int32, 1L);
            operand = new SwitchExpression(HandBuiltModel.Node(), value,
            [
                new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), f.F.Int32, null), null, operand),
            ], box);
        }

        var target = new LocalVariable("target", box) { Ownership = OwnershipKind.Owned };
        var body = HandBuiltModel.Block(Declare(slot, Fresh(box)), Declare(target, operand));
        var method = new Method("Keep", f.F.Int32, [], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Gauge, Body = body };

        var refusal = Assert.Single(Analyze(method));
        Assert.Equal("MIST0508", refusal.Number.Value);
        Assert.Contains("in 'target'", refusal.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ACollectionCannotKeepAnAssignmentResult()
    {
        var box = f.F.Engine;
        var slot = new LocalVariable("slot", box) { Ownership = OwnershipKind.Owned };
        var operand = new AssignmentExpression(HandBuiltModel.Node(37), Ref(slot), Fresh(box), box);
        var collection = new ArrayLiteralExpression(HandBuiltModel.Node(), box, [operand], f.Top);
        var body = HandBuiltModel.Block(Declare(slot, Fresh(box)), Run(collection));
        var method = new Method("Keep", f.F.Int32, [], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Gauge, Body = body };

        var refusal = Assert.Single(Analyze(method));
        Assert.Equal("MIST0508", refusal.Number.Value);
        Assert.Equal(38, refusal.Position().Start.Column);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SwappingOwningLocalsTakesBothSourcesBeforeReplacingEitherSlot(bool hasDrop)
    {
        var box = hasDrop ? OwnedSlotFragments.Class("Resource", new MemberModifiers { IsOwned = true }) : f.F.Engine;
        var context = Parameter("context", f.Gauge, Tier("frozen"));
        var members = new Dictionary<object, MemberSignature>();

        if(hasDrop)
        {
            var drop = new Method("Drop", f.F.Int32, [], default) { DeclaringType = box };
            box.MethodsList.Add(drop);
            members[drop] = NestedFragments.Reading(f.Gauge, Holder.Borrowed);
        }

        var first = new LocalVariable("first", box) { Ownership = OwnershipKind.Owned };
        var second = new LocalVariable("second", box) { Ownership = OwnershipKind.Owned };
        var pair = new TupleType([box, box]);
        var targets = new TupleLiteralExpression(HandBuiltModel.Node(), [Ref(first), Ref(second)], [null, null], pair);
        var values = new TupleLiteralExpression(HandBuiltModel.Node(), [Ref(second), Ref(first)], [null, null], pair);
        var assignment = new AssignmentExpression(HandBuiltModel.Node(), targets, values, pair);
        var swap = Run(assignment);
        var take = OwnedSlotFragments.Static("Take", f.F.Int32, UsesFragments.Taking("owned", box), UsesFragments.Taking("owned", box));
        var consumed = OwnedSlotFragments.Call(take, Ref(first), Ref(second));
        var body = HandBuiltModel.Block(Declare(first, Fresh(box)), Declare(second, Fresh(box)), NestedFragments.With(Ref(context), null, swap), Run(consumed));
        var method = new Method("Swap", f.F.Int32, [], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Gauge, Body = body };
        var signatures = new Signatures(members, new Dictionary<object, MemberSignature>(), new Dictionary<object, MemberSignature>());
        var findings = BodyCheck.Check(new CheckedBody(method, [body], Holder.Owner) { Body = body, Parameters = [context] }, signatures,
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

        var dropReads = new List<Use>();
        flow.Replay((entering, step) =>
        {
            _ = walk.Judge(entering, step, dropReads.Add);

            if(ReferenceEquals(step.Node, assignment))
            {
                _ = Assert.Contains(firstSlot, entering.Moved);
                _ = Assert.Contains(secondSlot, entering.Moved);
                var stores = UsesTable.Of(step, findings.View).SelectMany(call => call.Uses).ToArray();
                Assert.Equal([firstSlot, secondSlot], stores.Where(use => use.Action == UseAction.Replace).Select(use => use.Place));
            }

            if(ReferenceEquals(step.Node, swap) && step.Kind == FlowStepKind.End)
            {
                Assert.DoesNotContain(firstSlot, entering.Moved);
                Assert.DoesNotContain(secondSlot, entering.Moved);
                Assert.All(UsesTable.Of(step, findings.View).SelectMany(call => call.Uses).Where(use => use.DropTargets.IsEmpty), use =>
                {
                    Assert.Equal(UseAction.End, use.Action);
                    _ = Assert.Contains(use.Place, entering.Moved);
                });
            }
        });
        Assert.Empty(dropReads);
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