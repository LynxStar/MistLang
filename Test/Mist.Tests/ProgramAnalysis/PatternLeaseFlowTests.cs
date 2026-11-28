using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// ownership-v3 Requirement 10.1 over hand-built bodies: a type pattern lends its scrutinee for the pattern's scope, at a
/// tier inferred within borrowed and granted from the scrutinee's state, so a lender is usable again once that scope ends and
/// is refused once while the lease is live.
/// </summary>
[Trait("Tier", "2")]
public sealed class PatternLeaseFlowTests
{
    private readonly OwnedSlotFragments f = new();
    private readonly Method look;
    private readonly Method take;

    public PatternLeaseFlowTests()
    {
        look = f.Method(f.Engine, "Look", ThisTier.ReadonlyRef);
        take = Static("Take", f.Void, Parameter("e", f.Engine, OwnershipKind.Owned));
    }

    [Fact]
    public void ALenderIsUsableOnceThePatternsBranchEnds()
    {
        var x = Local("x", f.Engine, OwnershipKind.Owned);
        var n = Local("n", f.Engine, infers: true);

        Assert.Empty(Everything(Declare(x, New(f.Engine)), Test(Ref(x), n, Run(CallOn(Ref(n), f.Rev))), Run(CallOn(Ref(x), f.Rev))));
    }

    [Fact]
    public void MovingTheLenderWhileThePatternLeaseIsLiveIsRefusedOnce()
    {
        var x = Local("x", f.Engine, OwnershipKind.Owned);
        var n = Local("n", f.Engine, infers: true);

        var refused = Assert.Single(Everything(Declare(x, New(f.Engine)), Test(Ref(x), n, Run(Pass(take, Ref(x, 37))), Run(CallOn(Ref(n), look)))));

        Assert.Equal("MIST0229", refused.Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(refused.Location).Offset);
    }

    [Fact]
    public void ABindingOnlyOnePathMadeLendsNothingAfterTheJoin()
    {
        var x = Local("x", f.Engine, OwnershipKind.Owned);
        var m = Local("m", f.Engine, infers: true);
        var ok = Local("ok", f.Model.Type("Boolean"));

        Assert.Empty(Everything(Declare(x, New(f.Engine)), Declare(ok, Is(Ref(x), m)), Run(CallOn(Ref(x), f.Rev)), Run(Pass(take, Ref(x)))));
    }

    [Fact]
    public void ACopyOfAPatternVariableIsALeaseOfTheSameLender()
    {
        var x = Local("x", f.Engine, OwnershipKind.Owned);
        var r = Local("r", f.Engine, infers: true);
        var y = Local("y", f.Engine, infers: true);

        Assert.Empty(Everything(Declare(x, New(f.Engine)), Test(Ref(x), r, Declare(y, Ref(r)), Run(CallOn(Ref(y), look)))));
    }

    [Fact]
    public void AWriteThroughAPatternVariableOfAFrozenValueIsRefusedOnce()
    {
        var c = Bound(Parameter("c", f.Engine, OwnershipKind.Frozen));
        var d = Local("d", f.Engine, infers: true);

        var refused = Assert.Single(Everything(Test(Ref(c), d, Run(Assign(Access(Ref(d), f.Rpm, 37), HandBuiltModel.Literal(f.Int32, 4))))));

        Assert.Equal("MIST0570", refused.Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(refused.Location).Offset);
    }

    [Fact]
    public void HandingOnAPatternVariableOfAFieldLeaseIsOneMoveOutOfTheField()
    {
        var b = Bound(Parameter("b", f.Rig, OwnershipKind.Borrowed));
        var x = Local("x", f.Engine, infers: true);
        var r = Local("r", f.Engine, infers: true);

        var refused = Assert.Single(Everything(Declare(x, Access(Ref(b), f.First)), Test(Ref(x), r, Run(Pass(take, Ref(r, 37))))));

        Assert.Equal("MIST0584", refused.Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(refused.Location).Offset);
    }

    [Fact]
    public void APatternVariableIsInferredWithinBorrowed()
    {
        var x = Local("x", f.Engine, OwnershipKind.Owned);
        var n = Local("n", f.Engine, infers: true);
        var body = HandBuiltModel.Block(Declare(x, New(f.Engine)), Test(Ref(x), n, Run(CallOn(Ref(n), f.Rev))));

        Assert.Equal(ThisTier.Borrowed, LocalOwnership.For(body).Of(n));
    }

    [Fact]
    public void APatternVariableIsLeftWhereItsBranchEndsAndOnTheFailingExit()
    {
        var x = Local("x", f.Engine, OwnershipKind.Owned);
        var n = Local("n", f.Engine, infers: true);
        var branch = Test(Ref(x), n, Run(CallOn(Ref(n), f.Rev)));
        var loop = new WhileStatement(Is(Ref(x), Local("k", f.Engine, infers: true)), HandBuiltModel.Block(new BreakStatement()));
        var graph = FlowGraphBuilder.Build(HandBuiltModel.Block(Declare(x, New(f.Engine)), branch, loop));
        var left = graph.Blocks.SelectMany(block => block.Steps).Where(step => step.Kind == FlowStepKind.Leave).Select(step => step.Node).ToList();

        Assert.Equal(2, left.Count(node => ReferenceEquals(node, branch.Condition)));
        Assert.Equal(3, left.Count(node => ReferenceEquals(node, loop.Condition)));
    }

    private IfStatement Test(Expression scrutinee, LocalVariable binding, params Statement[] inside)
    {
        return new IfStatement(Is(scrutinee, binding), HandBuiltModel.Block(inside), null);
    }

    private IsPatternExpression Is(Expression scrutinee, LocalVariable binding)
    {
        return new IsPatternExpression(HandBuiltModel.Node(), scrutinee, new TypeTestPattern(HandBuiltModel.Node(), binding.Type, binding), f.Model.Type("Boolean"));
    }

    private static InvocationExpression Pass(Method method, params Expression[] arguments)
    {
        return new InvocationExpression(
            HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), method), arguments, method.ReturnType, method,
            [.. method.ParametersList.Select(parameter => parameter.Type)]);
    }

    private IReadOnlyList<Diagnostic> Everything(params Statement[] statements)
    {
        var member = f.Body(f.Rig, "M", ThisTier.Borrowed, statements);
        IProgramAnalyzer[] analyzers = [new OwnershipAnalyzer(), new SlotMoveAnalyzer(), new HandOutAnalyzer(), new LeaseWriteAnalyzer(), new TierInferenceAnalyzer()];
        return [.. analyzers.SelectMany(analyzer => f.Model.Analyze(analyzer, member.Body!, [.. f.Types], f.Rig, member))];
    }
}