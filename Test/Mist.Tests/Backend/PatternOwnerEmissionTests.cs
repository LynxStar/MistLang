using System.Text.RegularExpressions;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class PatternOwnerEmissionTests
{
    private readonly LifetimeFragments f = new();

    [Theory]
    [InlineData("fallthrough")]
    [InlineData("return")]
    [InlineData("break")]
    [InlineData("and")]
    [InlineData("negated")]
    public void TheMatchTransfersBeforeTheRestOfTheConditionAndTheBindingIsProtected(string shape)
    {
        var source = f.Local("source", f.Optional(f.Token), OwnershipKind.Owned);
        var binding = f.Local("binding", f.Token, OwnershipKind.Owned);
        var matched = new TypeTestPattern(HandBuiltModel.Node(), f.Token, binding) { MovesScrutinee = true };
        var receiver = Ref(source);
        Pattern written = shape == "negated" ? new NegatedPattern(HandBuiltModel.Node(), source.Type, matched) : matched;
        var test = new IsPatternExpression(HandBuiltModel.Node(), receiver, written, f.Boolean);
        Expression condition = shape == "and"
            ? new BinaryExpression(HandBuiltModel.Node(), test, BinaryOperatorKind.LogicalAnd, f.Condition(), f.Boolean)
            : test;
        var body = shape switch
        {
            "return" or "negated" => HandBuiltModel.Block(new ReturnStatement(null, null)),
            "break" => HandBuiltModel.Block(new BreakStatement()),
            _ => HandBuiltModel.Block(),
        };
        var branch = new IfStatement(condition, body, null, conditionBinds: true);
        Statement subject = shape == "break" ? f.While(HandBuiltModel.Block(branch)) : branch;
        var declaration = Declare(source, f.New(1));
        var handoff = new PatternHandoff(new MovingPatternSite(matched, binding, receiver, test, branch), source, Temporary: false);
        var plan = Plan(declaration, handoff);

        using var active = LifetimeLowering.Enter(plan);
        var emitted = Emitted(HandBuiltModel.Block(declaration, subject));

        InOrder(emitted, "try", "is Token", "MistOwnership.Bound", "= false)", "= true)", "finally", "binding.Drop();", "source?.Drop();");
        if(shape == "and")
        {
            InOrder(emitted, "= true)", " && ", "finally", "binding.Drop();");
        }
        else if(shape == "negated")
        {
            InOrder(emitted, "!(", "MistOwnership.Bound", "return;", "finally");
        }
        else if(shape is "return" or "break")
        {
            InOrder(emitted, "MistOwnership.Bound", shape + ";", "finally", "binding.Drop();");
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AGuardedSwitchArmReleasesBeforeTheNextArmChecksTheSameSource(bool temporary)
    {
        var source = f.Local("source", f.Optional(f.Token), OwnershipKind.Owned);
        var first = f.Local("first", f.Token, OwnershipKind.Owned);
        var second = f.Local("second", f.Token, OwnershipKind.Owned);
        Expression receiver = temporary ? f.New(1) : Ref(source);
        var firstPattern = new TypeTestPattern(HandBuiltModel.Node(), f.Token, first) { MovesScrutinee = true };
        var secondPattern = new TypeTestPattern(HandBuiltModel.Node(), f.Token, second) { MovesScrutinee = true };
        var arm = new SwitchArm(HandBuiltModel.Node(), firstPattern, f.Condition(), HandBuiltModel.Literal(f.Int32, 1));
        var next = new SwitchArm(HandBuiltModel.Node(), secondPattern, null, HandBuiltModel.Literal(f.Int32, 2));
        var fallback = new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), source.Type, null), null, HandBuiltModel.Literal(f.Int32, 0));
        var choice = new SwitchExpression(HandBuiltModel.Node(), receiver, [arm, next, fallback], f.Int32);
        var declaration = Declare(source, f.New(1));
        object holder = temporary ? receiver : source;
        var plan = Plan(declaration,
            new PatternHandoff(new MovingPatternSite(firstPattern, first, receiver, arm, arm), holder, temporary),
            new PatternHandoff(new MovingPatternSite(secondPattern, second, receiver, next, next), holder, Temporary: false));

        using var active = LifetimeLowering.Enter(plan);
        var emitted = Emitted(temporary ? HandBuiltModel.Block(Return(choice)) : HandBuiltModel.Block(declaration, Return(choice)));
        var gates = Regex.Match(emitted, @"if \((?<source>__e\d+) && (?<available>__e\d+)\)");
        Assert.True(gates.Success, emitted);
        var sourceFlag = gates.Groups["source"].Value;
        var available = gates.Groups["available"].Value;
        var gate = $"if ({sourceFlag} && {available})";

        InOrder(emitted, gate, "case Token first:", $"{available} = false;", $"{sourceFlag} = false;", "try", "if (!(", "break;", "goto ",
            "finally", "first.Drop();", gate, "case Token second:", $"{available} = false;", $"{sourceFlag} = false;", "second.Drop();", "case var _:");
    }

    [Fact]
    public void ASecondIsPatternChecksTheFirstPatternsSourceFlag()
    {
        var source = f.Local("source", f.Optional(f.Token), OwnershipKind.Owned);
        var first = f.Local("first", f.Token, OwnershipKind.Owned);
        var second = f.Local("second", f.Token, OwnershipKind.Owned);
        var firstPattern = new TypeTestPattern(HandBuiltModel.Node(), f.Token, first) { MovesScrutinee = true };
        var secondPattern = new TypeTestPattern(HandBuiltModel.Node(), f.Token, second) { MovesScrutinee = true };
        var firstTest = new IsPatternExpression(HandBuiltModel.Node(), Ref(source), firstPattern, f.Boolean);
        var secondTest = new IsPatternExpression(HandBuiltModel.Node(), Ref(source), secondPattern, f.Boolean);
        var condition = new BinaryExpression(HandBuiltModel.Node(), firstTest, BinaryOperatorKind.LogicalAnd, f.Condition(), f.Boolean);
        var next = new IfStatement(secondTest, HandBuiltModel.Block(), null);
        var branch = new IfStatement(condition, HandBuiltModel.Block(), next);
        var declaration = Declare(source, f.New(1));
        var plan = Plan(declaration,
            new PatternHandoff(new MovingPatternSite(firstPattern, first, firstTest.Scrutinee, firstTest, branch), source, Temporary: false),
            new PatternHandoff(new MovingPatternSite(secondPattern, second, secondTest.Scrutinee, secondTest, next), source, Temporary: false));

        using var active = LifetimeLowering.Enter(plan);
        var emitted = Emitted(HandBuiltModel.Block(declaration, branch));
        var clearedSource = Regex.Match(emitted, @"!\((?<flag>__e\d+) = false\)");
        Assert.True(clearedSource.Success, emitted);
        var gate = clearedSource.Groups["flag"].Value;

        InOrder(emitted, $"{gate} && source is Token", $"!({gate} = false)", "first.Drop();",
            $"{gate} && source is Token", $"!({gate} = false)", "second.Drop();");
    }

    [Fact]
    public void ADeclarationInitializerReleasesTheBindingBeforeTheNextStatement()
    {
        var source = f.Local("source", f.Optional(f.Token), OwnershipKind.Owned);
        var binding = f.Local("binding", f.Token, OwnershipKind.Owned);
        var receiver = Ref(source);
        var pattern = new TypeTestPattern(HandBuiltModel.Node(), f.Token, binding) { MovesScrutinee = true };
        var test = new IsPatternExpression(HandBuiltModel.Node(), receiver, pattern, f.Boolean);
        var declaration = Declare(source, f.New(1));
        var result = f.Local("matched", f.Boolean);
        var initializer = Declare(result, test);
        var handoff = new PatternHandoff(new MovingPatternSite(pattern, binding, receiver, test, initializer), source, Temporary: false);

        using var active = LifetimeLowering.Enter(Plan(declaration, handoff));
        var emitted = Emitted(HandBuiltModel.Block(declaration, initializer, Return(Ref(result))));

        InOrder(emitted, "bool matched;", "try", "matched = ", "MistOwnership.Bound", "= false)", "= true)",
            "finally", "binding.Drop();", "return matched;", "source?.Drop();");
    }

    [Fact]
    public void ASelectedTemporaryIsHeldUntilTheMatchHandsItToTheBinding()
    {
        var maybe = new Method("Maybe", f.Optional(f.Token), [], new MemberModifiers { IsStatic = true, IsOwned = true });
        var binding = f.Local("binding", f.Token, OwnershipKind.Owned);
        var pattern = new TypeTestPattern(HandBuiltModel.Node(), f.Token, binding) { MovesScrutinee = true };
        var receiver = new CoalesceExpression(HandBuiltModel.Node(), f.Call(maybe), f.New(2), f.Token);
        var test = new IsPatternExpression(HandBuiltModel.Node(), receiver, pattern, f.Boolean);
        var branch = new IfStatement(test, HandBuiltModel.Block(), null);
        var handoff = new PatternHandoff(new MovingPatternSite(pattern, binding, receiver, test, branch), receiver, Temporary: true);
        var plan = new LifetimePlan(new Dictionary<LocalVariable, LocalDeclarationStatement>());
        plan.Bind(handoff);
        plan.Cover(binding);
        plan.Owe(binding);

        using var active = LifetimeLowering.Enter(plan);
        var emitted = Emitted(HandBuiltModel.Block(branch));

        InOrder(emitted, "MistOwnership.Taken(", " ?? ", "is Token", "MistOwnership.Bound", "= false)", "= true)",
            "finally", "binding.Drop();", "finally", ".Drop();");
    }

    private static LifetimePlan Plan(LocalDeclarationStatement declaration, params PatternHandoff[] handoffs)
    {
        var plan = new LifetimePlan(new Dictionary<LocalVariable, LocalDeclarationStatement> { [declaration.Local] = declaration });
        foreach(var handoff in handoffs)
        {
            plan.Bind(handoff);
            plan.Cover(handoff.Site.Binding);
            plan.Owe(handoff.Site.Binding);
        }

        return plan;
    }

    private static void InOrder(string emitted, params string[] snippets)
    {
        var start = 0;
        foreach(var snippet in snippets)
        {
            var index = emitted.IndexOf(snippet, start, StringComparison.Ordinal);
            Assert.True(index >= 0, $"Expected '{snippet}' at or after {start} in:\n{emitted}");
            start = index + snippet.Length;
        }
    }
}