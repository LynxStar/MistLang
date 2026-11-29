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
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// ownership-v3 Requirement 8.3, 8.4, 8.5 and 8.7 over hand-built bodies: an exchange of an owned value takes from and
/// writes Owning_Slots only, neither operand holds the other, and the value a replace yields is owned. Each refusal is
/// the one complaint every exchange and ownership rule makes.
/// </summary>
[Trait("Tier", "2")]
public sealed class ExchangeOwnershipRefusalTests
{
    private readonly OwnedSlotFragments f = new();
    private readonly ClassType node = Class("Node", new MemberModifiers { IsOwned = true });
    private readonly UnionType optional;
    private readonly Field next;

    public ExchangeOwnershipRefusalTests()
    {
        optional = new UnionType([node, f.Void]);
        next = Hold(node, "Next", optional);
    }

    [Fact]
    public void AReplaceOfABorrowedBindingsOwnLocationIsRefusedOnce()
    {
        var s = Bound(Parameter("s", node, OwnershipKind.Borrowed));
        var mine = Local("mine", node, OwnershipKind.Owned);
        var steal = f.Body(f.Rig, "Steal", null, Declare(mine, new ReplaceExpression(HandBuiltModel.Node(37), Ref(s, 37), New(node), node)));

        var refused = Assert.Single(Everything(steal));

        Assert.Equal("MIST0576", refused.Number.Value);
        Assert.StartsWith("Cannot replace 's'", refused.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("a field with itself")]
    [InlineData("a local with itself")]
    [InlineData("a holder with a field of its own")]
    public void ASwapWhoseOperandsOverlapIsRefusedOnce(string shape)
    {
        var a = Local("a", optional, OwnershipKind.Owned);
        var holder = Hold(f.Rig, "H", optional);
        var (left, right, statements) = shape switch
        {
            "a field with itself" => ((Expression)Access(This(f.Rig), holder), (Expression)Access(This(f.Rig), holder), Array.Empty<Statement>()),
            "a local with itself" => (Ref(a), Ref(a), [Declare(a, New(node))]),
            _ => (Ref(a), Access(Ref(a), next), [Declare(a, New(node))]),
        };
        var swap = new SwapExpression(HandBuiltModel.Node(37), left, right, f.Void);
        var member = f.Body(f.Rig, "M", ThisTier.Borrowed, [.. statements, Run(swap)]);

        var refused = Assert.Single(Everything(member));

        Assert.Equal("MIST0583", refused.Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(refused.Location).Offset);
    }

    [Fact]
    public void ATakeIntoAFieldOfItsOwnSourceIsRefusedOnce()
    {
        var cur = Local("cur", optional, OwnershipKind.Owned);
        var take = new ReplaceExpression(HandBuiltModel.Node(), Ref(cur), new DefaultExpression(HandBuiltModel.Node(), optional), optional, isTake: true);
        var into = new AssignmentExpression(HandBuiltModel.Node(37), Access(Ref(cur), next), take, optional);
        var member = f.Body(f.Rig, "M", ThisTier.Borrowed, Declare(cur, New(node)), Run(into));

        var refused = Assert.Single(Everything(member));

        Assert.Equal("MIST0583", refused.Number.Value);
    }

    [Theory]
    [InlineData("a take of a field into an owned binding")]
    [InlineData("a replace returned owned")]
    [InlineData("a replace through a borrowed ref parameter")]
    public void AnExchangeOfAnOwningSlotYieldsAnOwnedValue(string shape)
    {
        var head = Hold(f.Rig, "Head", optional);
        var s = Bound(Parameter("s", node, OwnershipKind.Borrowed, isRef: true));
        Method member;
        switch(shape)
        {
            case "a take of a field into an owned binding":
                var take = new ReplaceExpression(HandBuiltModel.Node(), Access(This(f.Rig), head), new DefaultExpression(HandBuiltModel.Node(), optional), optional, isTake: true);
                member = f.Body(f.Rig, "Push", ThisTier.Borrowed, Declare(Local("rest", optional, OwnershipKind.Owned), take));
                break;
            case "a replace returned owned":
                member = new Method("Rotate", optional, [], DeclarationFragments.Public with { IsOwned = true })
                {
                    DeclaringType = f.Rig,
                    DeclaredThisTier = ThisTier.Borrowed,
                    Body = DeclarationFragments.Returning(new ReplaceExpression(HandBuiltModel.Node(), Access(This(f.Rig), head), New(node), optional)),
                };
                f.Rig.MethodsList.Add(member);
                break;
            default:
                member = f.Body(f.Rig, "Rotate", null, Declare(Local("old", node, OwnershipKind.Owned), new ReplaceExpression(HandBuiltModel.Node(), Ref(s), New(node), node)));
                break;
        }

        Assert.Empty(Everything(member));
    }

    [Fact]
    public void AReplaceOfAnOwningSlotWithALeaseIsRefusedOnceAsAnUnownedValue()
    {
        var head = Hold(f.Rig, "Head", node);
        var lent = Bound(Parameter("lent", node, OwnershipKind.Borrowed));
        var member = f.Body(f.Rig, "M", ThisTier.Borrowed, Declare(Local("old", node, OwnershipKind.Owned), new ReplaceExpression(HandBuiltModel.Node(), Access(This(f.Rig), head), Ref(lent, 37), node)));
        var found = Everything(member);

        Assert.Equal(["MIST0508", "MIST0264"], found.Select(diagnostic => diagnostic.Number.Value));
        var refused = found.Single(diagnostic => diagnostic.Number.Value == "MIST0264");

        Assert.Equal("MIST0264", refused.Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(refused.Location).Offset);
    }

    [Theory]
    [InlineData("the pattern variable itself")]
    [InlineData("a ref local over the pattern variable")]
    public void AReplaceOfAPatternVariablesOwnLocationIsRefusedByTheSlotRuleAndItsTier(string shape)
    {
        var top = Local("top", optional, OwnershipKind.Owned);
        var r = Local("r", node, infers: true);
        var alias = new LocalVariable("a", node) { IsRef = true };
        Statement[] inside = shape == "the pattern variable itself"
            ? [Declare(Local("x", node, OwnershipKind.Owned), new ReplaceExpression(HandBuiltModel.Node(), Ref(r, 37), New(node), node))]
            : [Declare(alias, Ref(r)), Declare(Local("x", node, OwnershipKind.Owned), new ReplaceExpression(HandBuiltModel.Node(), Ref(alias, 37), New(node), node))];
        var member = f.Body(f.Rig, "Steal", ThisTier.Borrowed, Declare(top, New(node)), Matching(Ref(top), r, inside));

        var refused = Everything(member);

        Assert.Equal(["MIST0576", "MIST0569"], refused.Select(diagnostic => diagnostic.Number.Value));
        Assert.Equal(37, Assert.IsType<SourceRange>(refused[0].Location).Offset);
    }

    [Fact]
    public void AReplaceOfAFieldReachedThroughABorrowedPatternVariableIsAdmitted()
    {
        var top = Local("top", optional, OwnershipKind.Owned);
        var r = Local("r", node, infers: true);
        var replace = new ReplaceExpression(HandBuiltModel.Node(), Access(Ref(r), next), New(node), optional);
        var member = f.Body(f.Rig, "Pop", ThisTier.Borrowed, Declare(top, New(node)), Matching(Ref(top), r, [Declare(Local("x", optional, OwnershipKind.Owned), replace)]));

        Assert.Empty(Everything(member));
    }

    [Theory]
    [InlineData("a field of the pattern variable", null)]
    [InlineData("the pattern variable itself", "MIST0576 MIST0569")]
    public void AReplaceThroughAPatternVariableOverAFieldOfThisIsJudgedAtItsTier(string slot, string? expected)
    {
        var head = Hold(f.Rig, "Head", optional);
        var r = Local("r", node, infers: true);
        var replace = slot == "the pattern variable itself"
            ? new ReplaceExpression(HandBuiltModel.Node(), Ref(r, 37), New(node), node)
            : new ReplaceExpression(HandBuiltModel.Node(), Access(Ref(r), next, 37), New(node), optional);
        var member = f.Body(f.Rig, "Pop", ThisTier.Borrowed, Matching(Access(This(f.Rig), head), r, [Declare(Local("x", replace.Type, OwnershipKind.Owned), replace)]));
        using var entered = Entered();

        var found = Everything(member);

        Assert.Equal(expected?.Split(' ') ?? [], found.Select(diagnostic => diagnostic.Number.Value));
        Assert.All(found, diagnostic => Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset));
    }

    [Fact]
    public void PopSwapsTheHeadWithTheNextFieldOfAPatternVariableOverTheTakenHead()
    {
        var head = Hold(f.Rig, "Head", optional);
        var top = Local("top", optional, OwnershipKind.Owned);
        var popped = Local("popped", node, infers: true);
        var take = new ReplaceExpression(HandBuiltModel.Node(), Access(This(f.Rig), head), new DefaultExpression(HandBuiltModel.Node(), optional), optional, isTake: true);
        var swap = new SwapExpression(HandBuiltModel.Node(), Access(This(f.Rig), head), Access(Ref(popped), next), f.Void);
        var member = f.Body(f.Rig, "Pop", ThisTier.Borrowed, Declare(top, take), Matching(Ref(top), popped, [Run(swap)]));
        using var entered = Entered();

        Assert.Empty(Everything(member));
    }

    [Fact]
    public void AReplaceOfAFieldReachedThroughAPatternVariableOfAFrozenValueIsRefusedByTheSlotRuleAndTheLeaseWriteRule()
    {
        var head = Hold(f.Rig, "Head", optional);
        var h = Bound(Parameter("h", f.Rig, OwnershipKind.Frozen));
        var r = Local("r", node, infers: true);
        var replace = new ReplaceExpression(HandBuiltModel.Node(), Access(Ref(r), next, 37), New(node), optional);
        var member = f.Body(f.Rig, "Pop", ThisTier.Borrowed, Matching(Access(Ref(h), head), r, [Declare(Local("x", optional, OwnershipKind.Owned), replace)]));

        var refused = Everything(member).Concat(f.Model.Analyze(new LeaseWriteAnalyzer(), member.Body!, [.. f.Types, node], f.Rig, member)).ToList();

        Assert.Equal(["MIST0576", "MIST0570"], refused.Select(diagnostic => diagnostic.Number.Value));
        Assert.All(refused, diagnostic => Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset));
    }

    [Fact]
    public void ASwapOfAHolderWithAFieldOfItsPatternVariableIsRefusedAsAnOverlapAndAsNoOwningSlot()
    {
        var a = Local("a", optional, OwnershipKind.Owned);
        var n = Local("n", node);
        var swap = new SwapExpression(HandBuiltModel.Node(37), Ref(a), Access(Ref(n), next), f.Void);
        var member = f.Body(f.Rig, "M", ThisTier.Borrowed, Declare(a, New(node)), Matching(Ref(a), n, [Run(swap)]));

        var refused = Everything(member);

        Assert.Equal(["MIST0583", "MIST0576"], refused.Select(diagnostic => diagnostic.Number.Value));
        Assert.Equal(37, Assert.IsType<SourceRange>(refused[0].Location).Offset);
    }

    [Fact]
    public void ATakeIntoALeaseIsRefusedAsNoOwningSlotAndAsALeaseOfAFreshValue()
    {
        var head = Hold(f.Rig, "Head", optional);
        var y = Bound(Parameter("y", optional, OwnershipKind.Frozen));
        var take = new ReplaceExpression(HandBuiltModel.Node(), Access(This(f.Rig), head), new DefaultExpression(HandBuiltModel.Node(), optional), optional, isTake: true);
        var member = f.Body(f.Rig, "M", ThisTier.Borrowed, Run(new AssignmentExpression(HandBuiltModel.Node(), Ref(y, 37), take, optional)));

        var found = Everything(member);

        Assert.Equal(["MIST0576", "MIST0568"], found.Select(diagnostic => diagnostic.Number.Value));
        Assert.StartsWith("Cannot take into 'y'", found[0].Message, StringComparison.Ordinal);
        Assert.StartsWith("Cannot give frozen 'y' a fresh value", found[1].Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ATakeOfAFieldIntoItselfThroughAFrozenLeaseIsRefusedAsATakeFromItselfAndAsNoOwningSlot()
    {
        var s = Bound(Parameter("s", node, OwnershipKind.Frozen));
        var take = new ReplaceExpression(HandBuiltModel.Node(), Access(Ref(s), next), new DefaultExpression(HandBuiltModel.Node(), optional), optional, isTake: true);
        var member = f.Body(f.Rig, "M", ThisTier.Borrowed, Run(new AssignmentExpression(HandBuiltModel.Node(), Access(Ref(s), next, 37), take, optional)));

        var found = f.Model.Analyze(new ExchangeAnalyzer(), member.Body!, [.. f.Types, node], f.Rig, member);

        Assert.Equal(["MIST0519", "MIST0576"], found.Select(diagnostic => diagnostic.Number.Value));
        Assert.StartsWith("Cannot take into 's.Next'", found[1].Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ATakeFromAFieldOfAReadonlyRefParameterIsTheReadonlyRulesOneRefusal()
    {
        var s = Bound(new Parameter("s", node, new ParameterModifier(IsReadonly: true, IsRef: true, OwnershipKind.Unrestricted)));
        var take = new ReplaceExpression(HandBuiltModel.Node(), Access(Ref(s), next), new DefaultExpression(HandBuiltModel.Node(), optional), optional, isTake: true);
        var member = f.Body(f.Rig, "M", ThisTier.Borrowed, Declare(Local("x", optional, OwnershipKind.Owned), take));
        IProgramAnalyzer[] analyzers = [new ExchangeAnalyzer(), new ReadonlyAnalyzer()];

        var refused = Assert.Single(analyzers.SelectMany(analyzer => f.Model.Analyze(analyzer, member.Body!, [.. f.Types, node], f.Rig, member)));

        Assert.Equal("MIST0252", refused.Number.Value);
    }

    [Theory]
    [InlineData(true, "MIST0252 MIST0576")]
    [InlineData(false, "MIST0252 MIST0252 MIST0576 MIST0576")]
    public void ASwapThroughReadonlyRefParametersIsReportedByTheReadonlyRuleAndTheSlotRule(bool oneParameter, string expected)
    {
        var other = Hold(node, "Other", optional);
        var s = Bound(new Parameter("s", node, new ParameterModifier(IsReadonly: true, IsRef: true, OwnershipKind.Unrestricted)));
        var u = Bound(new Parameter("u", node, new ParameterModifier(IsReadonly: true, IsRef: true, OwnershipKind.Unrestricted)));
        var swap = new SwapExpression(HandBuiltModel.Node(), Access(Ref(s), next), Access(Ref(oneParameter ? s : u), other), optional);
        var member = f.Body(f.Rig, "M", ThisTier.Borrowed, Run(swap));
        IProgramAnalyzer[] analyzers = [new ExchangeAnalyzer(), new ReadonlyAnalyzer()];

        var found = analyzers.SelectMany(analyzer => f.Model.Analyze(analyzer, member.Body!, [.. f.Types, node], f.Rig, member)).ToList();

        Assert.Equal(expected, string.Join(' ', found.Select(diagnostic => diagnostic.Number.Value).Order()));
    }

    [Fact]
    public void AnOwnedBindingOfAReplaceThroughAReadonlyRefParameterIsReportedByTheReadonlyRuleAndTheSlotRule()
    {
        var s = Bound(new Parameter("s", node, new ParameterModifier(IsReadonly: true, IsRef: true, OwnershipKind.Unrestricted)));
        var replace = new ReplaceExpression(HandBuiltModel.Node(), Access(Ref(s), next), New(node), optional);
        var member = f.Body(f.Rig, "M", ThisTier.Borrowed, Declare(Local("o", optional, OwnershipKind.Owned), replace));
        IProgramAnalyzer[] analyzers = [new ExchangeAnalyzer(), new ReadonlyAnalyzer(), new OwnershipAnalyzer()];

        var found = analyzers.SelectMany(analyzer => f.Model.Analyze(analyzer, member.Body!, [.. f.Types, node], f.Rig, member));

        Assert.Equal(["MIST0252", "MIST0576"], found.Select(diagnostic => diagnostic.Number.Value).Order());
    }

    [Fact]
    public void ATaskTakenFromAFieldIsAnOwnedValue()
    {
        var task = f.Model.Type("ValueTask<>");
        task.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Linear, IsIntrinsic = true };
        task.MethodsList.Add(new Method("Drop", f.Int32, [], new MemberModifiers { IsIntrinsic = true }) { DeclaringType = task });
        var pending = new UnionType([f.Model.Interner.GetOrCreateConstructedType(task, [f.Int32]), f.Void]);
        var field = Hold(f.Rig, "Pending", pending);
        var take = new ReplaceExpression(HandBuiltModel.Node(), Access(This(f.Rig), field), new DefaultExpression(HandBuiltModel.Node(), pending), pending, isTake: true);
        var member = f.Body(f.Rig, "Finish", ThisTier.Borrowed, Declare(Local("p", pending, OwnershipKind.Owned), take));

        Assert.Empty(Everything(member));
    }

    private IfStatement Matching(Expression scrutinee, LocalVariable binding, Statement[] inside)
    {
        var test = new IsPatternExpression(HandBuiltModel.Node(), scrutinee, new TypeTestPattern(HandBuiltModel.Node(), node, binding), f.Model.Type("Boolean"));
        return new IfStatement(test, HandBuiltModel.Block(inside), null);
    }

    private IDisposable Entered()
    {
        var unit = new CompilationUnit { SourcePath = "hand-built.mist" };
        unit.Types.AddRange([.. f.Types.OfType<DeclaredType>(), node]);
        f.Model.Model.AddSelfAssembly("Probe", isLibrary: true).CompilationUnits.Add(unit);
        return FlowGraphs.Enter(f.Model.Model);
    }

    private IReadOnlyList<Diagnostic> Everything(Method member)
    {
        IProgramAnalyzer[] analyzers = [new ExchangeAnalyzer(), new OwnershipAnalyzer(), new SlotMoveAnalyzer(), new TierAnalyzer(), new HandOutAnalyzer(), new TierInferenceAnalyzer()];
        return [.. analyzers.SelectMany(analyzer => f.Model.Analyze(analyzer, member.Body!, [.. f.Types, node], f.Rig, member))];
    }
}