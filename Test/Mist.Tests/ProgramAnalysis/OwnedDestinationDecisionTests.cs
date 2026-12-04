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
            () => Assert.Equal(step, refusal.Step),
            () => Assert.Equal([new Place(first), new Place(second)], replacements));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TakingATupleAssignmentResultRefusesASecondMoveFromTheSameSlot(bool deconstruct)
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
        Assert.Equal((new Place(slot), UseAction.Move), (refusal.Refusal.Use.Place, refusal.Refusal.Use.Action));
    }

    [Theory]
    [InlineData("owned", true)]
    [InlineData("inferred", true)]
    [InlineData("deconstructed", true)]
    [InlineData("owned", false)]
    [InlineData("inferred", false)]
    [InlineData("deconstructed", false)]
    public void TakingASelectedAssignmentResultChecksTheElementsOfEachArm(string binding, bool repeated)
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
        if(repeated)
        {
            var refusal = Assert.Single(findings.Uses);
            Assert.Same(take, refusal.Step.Node);
            Assert.Equal((new Place(a), UseAction.Move), (refusal.Refusal.Use.Place, refusal.Refusal.Use.Action));
        }
        else
        {
            Assert.Empty(findings.Uses);
        }

        AssignmentExpression assign(LocalVariable first, LocalVariable second)
        {
            var targets = new TupleLiteralExpression(HandBuiltModel.Node(), [Ref(first), Ref(second)], [null, null], pair);
            var values = new TupleLiteralExpression(HandBuiltModel.Node(), [Fresh(box), Fresh(box)], [null, null], pair);
            return new AssignmentExpression(HandBuiltModel.Node(), targets, values, pair);
        }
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