using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.RuntimeDependentValues;

/// <summary>
/// A switch or <c>??</c> passed to a method's inferred dependent parameter, typed with the method's open parameter as
/// the binder target-types it, judged through the refinement analyzer over a hand-built body: each arm and operand
/// meets the binding the first argument gives, with the facts in hand where it was evaluated, and not the open type
/// (runtime-dependent-values Requirement 8.4).
/// </summary>
[Trait("Tier", "2")]
public sealed class InferredBindingOperandFlowTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly LocalVariable n;
    private readonly LocalVariable m;
    private readonly ConstructedType open;
    private readonly Method blit;

    public InferredBindingOperandFlowTests()
    {
        n = new LocalVariable("n", slots.ZeroOrPositive);
        m = new LocalVariable("m", slots.ZeroOrPositive);
        var size = slots.Dependent("N");
        open = slots.ArrayOf(size);
        blit = new Method("Blit", slots.Refinements.Built.Type("Void"), [new Parameter("source", open), new Parameter("target", open)], new MemberModifiers());
        blit.TypeParametersList.Add(size);
    }

    private Expression Created(LocalVariable length)
    {
        return slots.Create(slots.Capture(length));
    }

    private SwitchExpression Switched(Expression first, Expression second, LocalVariable? tested = null)
    {
        return new SwitchExpression(HandBuiltModel.Node(), HandBuiltRefinements.Read(tested ?? n),
            [
                new SwitchArm(HandBuiltModel.Node(), slots.Refinements.Compare(slots.Int, ComparisonKind.Equal, 1L), null, first),
                new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), slots.Int, null), null, second),
            ],
            open);
    }

    private IReadOnlyList<Diagnostic> Blitted(Func<LocalVariable, Expression> second)
    {
        var creation = slots.Create(slots.Capture(n));
        var a = new LocalVariable("a", creation.Type);
        var length = new SlotCapture("a.Length", slots.ZeroOrPositive, slots.Int, slots.Refinements.Length(HandBuiltRefinements.Read(a)), 42);
        var inferred = slots.ArrayOf(length.Value);
        var call = new InvocationExpression(
            HandBuiltModel.Node(), slots.Refinements.Literal(0L), [HandBuiltRefinements.Read(a), second(a)], blit.ReturnType, blit, [inferred, inferred])
        {
            Captures = [length],
        };

        return slots.Refinements.Built.Analyze(new RefinementAnalyzer(), HandBuiltModel.Block(new LocalDeclarationStatement(a, creation), HandBuiltRefinements.Evaluate(call)));
    }

    private static void AssertRefusedAgainstTheBinding(IReadOnlyList<Diagnostic> diagnostics)
    {
        var refused = Assert.Single(diagnostics);

        Assert.Equal("MIST0640", refused.Number.Value);
        Assert.Contains("'int[m]' is not proven to be 'int[a.Length]': 'm' and 'a.Length' are not proven identical", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ASwitchWhoseArmsAreEachCreatedWithTheBindersLengthMeetsTheInferredBinding()
    {
        Assert.Empty(Blitted(_ => Switched(Created(n), Created(n))));
    }

    [Fact]
    public void ASwitchWhoseArmsDifferButEachCarryTheBindersLengthMeetsTheInferredBinding()
    {
        Assert.Empty(Blitted(a => Switched(HandBuiltRefinements.Read(a), Created(n))));
    }

    [Fact]
    public void ANestedSwitchMeetsTheInferredBindingThroughEveryArm()
    {
        Assert.Empty(Blitted(_ => Switched(Switched(Created(n), Created(n), m), Created(n))));
    }

    [Fact]
    public void ASwitchInsideACoalesceMeetsTheInferredBinding()
    {
        Assert.Empty(Blitted(a => new CoalesceExpression(HandBuiltModel.Node(), HandBuiltRefinements.Read(a), Switched(Created(n), Created(n)), open)));
    }

    [Fact]
    public void AnArmCreatedWithAnotherLengthIsRefusedAgainstTheInferredBinding()
    {
        AssertRefusedAgainstTheBinding(Blitted(_ => Switched(Created(n), Created(m))));
    }

    [Fact]
    public void AnArmOfANestedSwitchCreatedWithAnotherLengthIsRefusedAgainstTheInferredBinding()
    {
        AssertRefusedAgainstTheBinding(Blitted(_ => Switched(Switched(Created(n), Created(m), m), Created(n))));
    }

    [Fact]
    public void ACoalesceOperandCreatedWithAnotherLengthIsRefusedAgainstTheInferredBinding()
    {
        AssertRefusedAgainstTheBinding(Blitted(a => new CoalesceExpression(HandBuiltModel.Node(), HandBuiltRefinements.Read(a), Created(m), open)));
    }
}