using System.Text.RegularExpressions;
using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed partial class PatternOwnerEmissionTests
{
    private readonly LifetimeFragments f = new();

    [Fact]
    public void RejectingTheLastTaskPatternClearsItsReleaseBeforeAwaitingIt()
    {
        var type = new ConstructedType(f.Model.Type("Task<>"), [f.Int32]);
        var make = new Method("Make", type, [], new MemberModifiers { IsStatic = true });
        var receiver = f.Call(make);
        var binding = f.Local("task", type);
        var pattern = new TypeTestPattern(HandBuiltModel.Node(), type, binding);
        var arm = new SwitchArm(HandBuiltModel.Node(), pattern, f.Condition(), HandBuiltModel.Literal(f.Int32, 1));
        var fallback = new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), type, null), null, HandBuiltModel.Literal(f.Int32, 0));
        var choice = new SwitchExpression(HandBuiltModel.Node(), receiver, [arm, fallback], f.Int32);
        var plan = new LifetimePlan(new FlowGraphs(), new Dictionary<LocalVariable, LocalDeclarationStatement>());
        plan.Bind(new RelevantPatternLifetime(new MovingPatternSite(pattern, binding, receiver, arm, arm)));

        using var active = LifetimeLowering.Enter(plan);
        var emitted = Emitted(HandBuiltModel.Block(Return(choice)));
        var helper = Regex.Match(emitted, @"static async .*Task<bool> (?<name>__e\d+)\(").Groups["name"].Value;
        Assert.NotEmpty(helper);
        InOrder(emitted, "await value;", "return false;", "switch (", " when ", "= 0) == 0 && await " + helper, "&& false", "finally");
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void ARefReadAfterTaskPatternCleanupUsesReplayOrReportsTheOriginalAlias(bool indirect, bool readInArm)
    {
        var type = f.Task;
        var source = f.Local("source", f.Int32);
        var alias = new LocalVariable("alias", f.Int32) { IsRef = true, DeclarationNode = HandBuiltModel.Node() };
        var box = f.Local("box", f.Box);
        var location = indirect ? new MemberAccessExpression(HandBuiltModel.Node(), Ref(box), "N", f.Int32) : (Expression)Ref(source);
        var receiver = f.Call(new Method("Make", type, [], new MemberModifiers { IsStatic = true }));
        var binding = f.Local("task", type);
        var pattern = new TypeTestPattern(HandBuiltModel.Node(), type, binding);
        Expression value = readInArm ? Ref(alias) : HandBuiltModel.Literal(f.Int32, 1);
        var arm = new SwitchArm(HandBuiltModel.Node(), pattern, null, value);
        var choice = new SwitchExpression(HandBuiltModel.Node(), receiver, [arm], f.Int32);
        var plan = new LifetimePlan(new FlowGraphs(), new Dictionary<LocalVariable, LocalDeclarationStatement>());
        plan.Bind(new RelevantPatternLifetime(new MovingPatternSite(pattern, binding, receiver, arm, arm)));
        var body = HandBuiltModel.Block(Declare(alias, location), Declare(f.Local("result", f.Int32), choice), Return(Ref(alias)));
        var diagnostics = new DiagnosticBag();
        var writer = new CSharpWriter();

        using var active = LifetimeLowering.Enter(plan);
        BodyEmitter.EmitBlock(body, writer, diagnostics);

        if(indirect)
        {
            Assert.Equal(BackendDiagnostics.LentLocationInAsync.Number, Assert.Single(diagnostics.ToImmutableArray()).Number);
        }
        else
        {
            Assert.Empty(diagnostics.ToImmutableArray());
            InOrder(writer.ToString(), "await task;", "return source;");
        }
    }

    [Fact]
    public void ARelevantIfBindingIsReleasedAfterTheBodyOrBeforeTheElse()
    {
        var make = new Method("Make", f.Shared, [], new MemberModifiers { IsStatic = true });
        var binding = f.Local("binding", f.Shared);
        var pattern = new TypeTestPattern(HandBuiltModel.Node(), f.Shared, binding);
        var receiver = f.Call(make);
        var test = new IsPatternExpression(HandBuiltModel.Node(), receiver, pattern, f.Boolean);
        var condition = new BinaryExpression(HandBuiltModel.Node(), test, BinaryOperatorKind.LogicalAnd, f.Condition(), f.Boolean);
        var branch = new IfStatement(condition, HandBuiltModel.Block(new ReturnStatement(null, null)), HandBuiltModel.Block(Run(f.Call(f.Risky))));
        var plan = new LifetimePlan(new FlowGraphs(), new Dictionary<LocalVariable, LocalDeclarationStatement>());
        plan.Bind(new RelevantPatternLifetime(new MovingPatternSite(pattern, binding, receiver, test, branch)));

        using var active = LifetimeLowering.Enter(plan);
        var emitted = Emitted(HandBuiltModel.Block(branch));
        var flag = Regex.Match(emitted, @"Shared binding = default!;\s*var (?<flag>__e\d+) = false;").Groups["flag"].Value;

        Assert.NotEmpty(flag);
        _ = Assert.Single(Regex.Matches(emitted, @"Make\("));
        InOrder(emitted, "try", "is Shared", "MistOwnership.Bound", $"({flag} = true)", "&& flag", "return;", "else",
            $"if ({flag})", $"{flag} = false;", "binding.Drop();", "Sink.Risky()", "finally", $"if ({flag})", "binding.Drop();");
    }

    [Fact]
    public void ARelevantIfBindingAcquiresCleanupAfterItsWholePatternMatches()
    {
        var make = new Method("Make", f.Shared, [], new MemberModifiers { IsStatic = true });
        var binding = f.Local("binding", f.Shared);
        var pattern = new TypeTestPattern(HandBuiltModel.Node(), f.Shared, binding);
        var tail = new TypeTestPattern(HandBuiltModel.Node(), f.Shared, null);
        var conjunction = new ConjunctionPattern(HandBuiltModel.Node(), f.Shared, [pattern, tail]);
        var receiver = f.Call(make);
        var test = new IsPatternExpression(HandBuiltModel.Node(), receiver, conjunction, f.Boolean);
        var condition = new BinaryExpression(HandBuiltModel.Node(), test, BinaryOperatorKind.LogicalAnd, f.Condition(), f.Boolean);
        var branch = new IfStatement(condition, HandBuiltModel.Block(Return(f.Call(f.Risky))), HandBuiltModel.Block(Return(HandBuiltModel.Literal(f.Int32, 0))));
        var plan = new LifetimePlan(new FlowGraphs(), new Dictionary<LocalVariable, LocalDeclarationStatement>());
        plan.Bind(new RelevantPatternLifetime(new MovingPatternSite(pattern, binding, receiver, test, branch)));

        using var active = LifetimeLowering.Enter(plan);
        var emitted = Emitted(HandBuiltModel.Block(branch));

        _ = Assert.Single(Regex.Matches(emitted, @"Make\("));
        InOrder(emitted, "is Shared", " and Shared", "MistOwnership.Bound", "= true)", "&& flag", "return Sink.Risky();",
            "else", "binding.Drop();", "return 0;");
    }

    [Fact]
    public void ARelevantSwitchStoresTheChosenConstructionStateWithoutReplayingTheSubject()
    {
        var receiver = f.Call(new Method("Make", f.Shared, [], new MemberModifiers { IsStatic = true }));
        var binding = f.Local("binding", f.Shared);
        var pattern = new TypeTestPattern(HandBuiltModel.Node(), f.Shared, binding);
        var type = f.DisciplinedValue("struct", SubstructuralDiscipline.Relevant);
        var arm = new SwitchArm(HandBuiltModel.Node(), pattern, f.Condition(), Ref(f.Local("left", type)));
        var fallback = new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), f.Shared, null), null, Fresh(type));
        var choice = new SwitchExpression(HandBuiltModel.Node(), receiver, [arm, fallback], type);
        var declaration = Declare(f.Local("picked", type), choice);
        var plan = Plan(declaration);
        plan.Bind(new RelevantPatternLifetime(new MovingPatternSite(pattern, binding, receiver, arm, arm)));

        using var construction = ConstructionLowering.Enter();
        using var active = LifetimeLowering.Enter(plan);
        var emitted = Emitted(HandBuiltModel.Block(declaration));

        _ = Assert.Single(Regex.Matches(emitted, @"Make\("));
        var slot = Assert.Single(Regex.Matches(emitted, @"MistConstruction\.State Constructed\) (?<name>__e\d+);"));
        var name = slot.Groups["name"].Value;
        InOrder(emitted, $"{name} = MistConstruction.Read", $"{name} = MistConstruction.Read", ".Drop();", $"MistConstruction.Store({name}, out ");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ARelevantSwitchPreservesAnonymousResultTypeInference(bool tupleResult)
    {
        var make = new Method("Make", f.Shared, [], new MemberModifiers { IsStatic = true });
        var receiver = f.Call(make);
        var binding = f.Local("binding", f.Shared);
        var pattern = new TypeTestPattern(HandBuiltModel.Node(), f.Shared, binding);
        var shape = new AnonymousType(["Id"], [f.Int32]);
        var tuple = new TupleType([shape, f.Int32]);
        var arm = new SwitchArm(HandBuiltModel.Node(), pattern, null, result(1));
        var fallback = new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), f.Shared, null), null, result(0));
        var choice = new SwitchExpression(HandBuiltModel.Node(), receiver, [arm, fallback], arm.Result.Type);
        var plan = new LifetimePlan(new FlowGraphs(), new Dictionary<LocalVariable, LocalDeclarationStatement>());
        plan.Bind(new RelevantPatternLifetime(new MovingPatternSite(pattern, binding, receiver, arm, arm)));

        using var active = LifetimeLowering.Enter(plan);
        var emitted = Emitted(HandBuiltModel.Block(Declare(f.Local("picked", choice.Type), choice)));
        var slot = Regex.Match(emitted, @"var (?<name>__e\d+) = true \? default! : (?<witness>.*);");

        Assert.True(slot.Success, emitted);
        Assert.Contains("new { Id = default(int)! }", slot.Groups["witness"].Value, StringComparison.Ordinal);
        if(tupleResult)
        {
            Assert.Matches(@"static \(__e\d+, \w+\) __e\d+<__e\d+>", emitted);
        }

        var name = slot.Groups["name"].Value;
        _ = Assert.Single(Regex.Matches(emitted, @"Make\("));
        InOrder(emitted, slot.Value, "Make(", "case Shared binding:", $"{name} = ", "new { Id = 1 }", "finally", "binding.Drop();",
            "case var _:", $"{name} = ", "new { Id = 0 }", $"var picked = {name};");

        Expression result(int id)
        {
            var value = HandBuiltModel.Literal(f.Int32, id);
            var anonymous = new AnonymousObjectExpression(HandBuiltModel.Node(), [value], shape);
            return tupleResult ? new TupleLiteralExpression(HandBuiltModel.Node(), [anonymous, value], [null, null], tuple) : anonymous;
        }
    }

    [Fact]
    public void ARelevantSwitchBindingIsReleasedOnGuardFailureOrArmExit()
    {
        var make = new Method("Make", f.Shared, [], new MemberModifiers { IsStatic = true });
        var binding = f.Local("binding", f.Shared);
        var pattern = new TypeTestPattern(HandBuiltModel.Node(), f.Shared, binding);
        var receiver = f.Call(make);
        var arm = new SwitchArm(HandBuiltModel.Node(), pattern, f.Condition(), f.Call(f.Risky));
        var fallback = new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), f.Shared, null), null, HandBuiltModel.Literal(f.Int32, 0));
        var choice = new SwitchExpression(HandBuiltModel.Node(), receiver, [arm, fallback], f.Int32);
        var plan = new LifetimePlan(new FlowGraphs(), new Dictionary<LocalVariable, LocalDeclarationStatement>());
        plan.Bind(new RelevantPatternLifetime(new MovingPatternSite(pattern, binding, receiver, arm, arm)));

        using var active = LifetimeLowering.Enter(plan);
        var emitted = Emitted(HandBuiltModel.Block(Return(choice)));

        var slots = Regex.Match(emitted, @"var (?<selector>__e\d+) = 0;\s*Shared (?<temp>__e\d+) = default!;");
        var reject = Regex.Match(emitted, @"static bool (?<name>__e\d+)\(ref int active, ref Shared value\)");
        Assert.True(slots.Success && reject.Success, emitted);
        var selector = slots.Groups["selector"].Value;
        var temp = slots.Groups["temp"].Value;
        var name = reject.Groups["name"].Value;
        _ = Assert.Single(Regex.Matches(emitted, @"switch \("));
        _ = Assert.Single(Regex.Matches(emitted, @"Make\("));
        InOrder(emitted, reject.Value, "active = 0;", "value.Drop();", "try", "Make(", "case Shared ", " when ",
            $"({temp} = ", $"({selector} = 1) == 1", $"flag || ({name}(ref {selector}, ref {temp}) && false)",
            "Sink.Risky()", "case var _:", "finally", $"if ({selector} == 1)", $"{selector} = 0;", $"{temp}.Drop();");
    }

    [Fact]
    public void ARejectedRelevantBindingDefersItsReleaseUntilTheSwitchFindsTheLastBinding()
    {
        var make = new Method("Make", f.Shared, [], new MemberModifiers { IsStatic = true });
        var receiver = f.Call(make);
        var firstPattern = new TypeTestPattern(HandBuiltModel.Node(), f.Shared, f.Local("first", f.Shared));
        var secondPattern = new TypeTestPattern(HandBuiltModel.Node(), f.Shared, f.Local("second", f.Shared));
        var first = new SwitchArm(HandBuiltModel.Node(), firstPattern, f.Condition(), HandBuiltModel.Literal(f.Int32, 1));
        var second = new SwitchArm(HandBuiltModel.Node(), secondPattern, f.Condition(), HandBuiltModel.Literal(f.Int32, 2));
        var fallback = new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), f.Shared, null), null, f.Call(f.Risky));
        var choice = new SwitchExpression(HandBuiltModel.Node(), receiver, [first, second, fallback], f.Int32);
        var plan = new LifetimePlan(new FlowGraphs(), new Dictionary<LocalVariable, LocalDeclarationStatement>());
        plan.Bind(new RelevantPatternLifetime(new MovingPatternSite(firstPattern, firstPattern.Binding!, receiver, first, first)));
        plan.Bind(new RelevantPatternLifetime(new MovingPatternSite(secondPattern, secondPattern.Binding!, receiver, second, second)));

        using var active = LifetimeLowering.Enter(plan);
        var emitted = Emitted(HandBuiltModel.Block(Return(choice)));
        var slots = Regex.Match(emitted, @"var (?<selector>__e\d+) = 0;\s*Shared (?<temp>__e\d+) = default!;");

        Assert.True(slots.Success, emitted);
        var selector = slots.Groups["selector"].Value;
        var temp = slots.Groups["temp"].Value;
        _ = Assert.Single(Regex.Matches(emitted, @"switch \("));
        _ = Assert.Single(Regex.Matches(emitted, @"Make\("));
        InOrder(emitted,
            "switch (", "case Shared ", " when ", $"({temp} = ", $"({selector} = 1) == 1", "&& flag:",
            "case Shared ", " when ", $"({selector} = 2) == 2", "flag || ",
            "case var _:", $"if ({selector} == 1)", $"{selector} = 0;", $"{temp}.Drop();", "Sink.Risky()",
            "finally", $"if ({selector} == 1)", $"{selector} = 0;", $"{temp}.Drop();");
    }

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
        var next = Run(f.Call(f.Risky));
        Statement subject = shape == "break" ? f.While(HandBuiltModel.Block(branch, next)) : branch;
        var declaration = Declare(source, f.New(1));
        var handoff = new PatternHandoff(new MovingPatternSite(matched, binding, receiver, test, branch), source, Temporary: false);
        var plan = Plan(declaration, handoff);

        using var active = LifetimeLowering.Enter(plan);
        var emitted = shape == "break"
            ? Emitted(HandBuiltModel.Block(declaration, subject))
            : Emitted(HandBuiltModel.Block(declaration, subject, next));
        var flag = Regex.Match(emitted, @"Token binding = default!;\s*var (?<flag>__e\d+) = false;").Groups["flag"].Value;
        Assert.NotEmpty(flag);

        InOrder(emitted, "try", "is Token", "MistOwnership.Bound", "= false)", $"({flag} = true)", "finally", $"if ({flag})", $"{flag} = false;", "binding.Drop();",
            "Sink.Risky()", "source?.Drop();");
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
            new PatternHandoff(new MovingPatternSite(secondPattern, second, receiver, next, next), holder, temporary));

        using var active = LifetimeLowering.Enter(plan);
        var emitted = Emitted(temporary ? HandBuiltModel.Block(Return(choice)) : HandBuiltModel.Block(declaration, Return(choice)));
        var gates = Regex.Match(emitted, @"if \((?<source>__e\d+) && (?<available>__e\d+)\)");
        Assert.True(gates.Success, emitted);
        var sourceFlag = gates.Groups["source"].Value;
        var available = gates.Groups["available"].Value;
        var gate = $"if ({sourceFlag} && {available})";

        InOrder(emitted, gate, "case Token first:", $"{available} = false;", $"{sourceFlag} = false;", "try", "if (!(", "break;", "goto ",
            "finally", "first.Drop();", gate, "case Token second:", $"{available} = false;", $"{sourceFlag} = false;", "second.Drop();", "case var _:");
        var owned = Regex.Match(emitted, @"case Token first:\s*\{\s*" + available + @" = false;\s*" + sourceFlag + @" = false;\s*var (?<flag>__e\d+) = true;");
        Assert.True(owned.Success, emitted);
        InOrder(emitted, "case Token first:", $"if ({owned.Groups["flag"].Value})", "first.Drop();");
    }

    [Theory]
    [InlineData("class", "call", false)]
    [InlineData("struct", "call", true)]
    [InlineData("struct", "switch", false)]
    [InlineData("struct", "coalesce", true)]
    public void AFailedPlainArmReturnsItsLiveTemporaryBeforeTheNextArmsTest(string shape, string selection, bool laterOwned)
    {
        var type = f.DisciplinedValue(shape, SubstructuralDiscipline.Linear);
        var source = f.Local("source", type, OwnershipKind.Owned);
        var make = new Method("Make", type, [], new MemberModifiers { IsStatic = true, IsOwned = true }) { DeclaringType = f.Sink };
        var maybe = new Method("Maybe", f.Optional(type), [], new MemberModifiers { IsStatic = true, IsOwned = true }) { DeclaringType = f.Sink };
        var receiver = selection switch
        {
            "coalesce" => new CoalesceExpression(HandBuiltModel.Node(), f.Call(maybe), f.Call(make), type),
            "switch" => f.Selected(selection, f.Call(make), f.Call(make)),
            _ => f.Call(make),
        };
        var first = f.Local("first", type, OwnershipKind.Owned);
        var second = f.Local("second", type, OwnershipKind.Owned);
        var firstPattern = new TypeTestPattern(HandBuiltModel.Node(), type, first);
        var secondPattern = new TypeTestPattern(HandBuiltModel.Node(), type, second) { MovesScrutinee = laterOwned };
        var mutate = new Method("Bump", f.Boolean, [], default) { DeclaringType = (ConcreteType)type };
        var guard = new InvocationExpression(HandBuiltModel.Node(), new MemberAccessExpression(HandBuiltModel.Node(), Ref(first), mutate.Name, f.Boolean), [], f.Boolean, mutate, []);
        var arm = new SwitchArm(HandBuiltModel.Node(), firstPattern, guard, HandBuiltModel.Literal(f.Int32, 1));
        var next = new SwitchArm(HandBuiltModel.Node(), secondPattern, null, HandBuiltModel.Literal(f.Int32, 2));
        var choice = new SwitchExpression(HandBuiltModel.Node(), receiver, [arm, next], f.Int32);
        var plan = Plan(Declare(source, Fresh(type)),
            new PatternHandoff(new MovingPatternSite(firstPattern, first, receiver, arm, arm) { ResumesOnFailure = true }, receiver, Temporary: true),
            new PatternHandoff(new MovingPatternSite(secondPattern, second, receiver, next, next), receiver, Temporary: true));

        using var active = LifetimeLowering.Enter(plan);
        var emitted = Emitted(HandBuiltModel.Block(Return(choice)));
        var gates = Regex.Match(emitted, @"if \((?<source>__e\d+) && (?<available>__e\d+)\)");
        Assert.True(gates.Success, emitted);
        var sourceFlag = gates.Groups["source"].Value;
        var available = gates.Groups["available"].Value;
        var binding = Regex.Match(emitted, @"case Value first:\s*\{\s*" + available + @" = false;\s*" + sourceFlag + @" = false;\s*var (?<flag>__e\d+) = true;");
        Assert.True(binding.Success, emitted);
        var flag = binding.Groups["flag"].Value;
        var stored = Regex.Match(emitted, @"Value (?<stored>__e\d+) = default!;").Groups["stored"].Value;
        var scrutinee = Regex.Match(emitted, @"var (?<scrutinee>__e\d+) = MistOwnership\.Taken\(").Groups["scrutinee"].Value;
        Assert.NotEmpty(stored);
        Assert.NotEmpty(scrutinee);

        InOrder(emitted, "case Value first:", "if (!(first.Bump()))", $"if ({flag})", $"{scrutinee} = {stored} = (Value)first;",
            $"{sourceFlag} = true;", $"{available} = true;", $"{flag} = false;", "break;", "finally", $"if ({flag})", "first.Drop();",
            $"if ({sourceFlag} && {available})", "case Value second:", $"{sourceFlag} = false;", "second.Drop();", $"if ({sourceFlag})", $"{stored}.Drop();");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ADiscardAfterAGuardedOwningArmDoesNotReadTheScrutinee(bool temporary)
    {
        var source = f.Local("source", f.Optional(f.Token), OwnershipKind.Owned);
        var first = f.Local("first", f.Token, OwnershipKind.Owned);
        Expression receiver = temporary ? f.New(1) : Ref(source);
        var pattern = new TypeTestPattern(HandBuiltModel.Node(), f.Token, first) { MovesScrutinee = true };
        var arm = new SwitchArm(HandBuiltModel.Node(), pattern, f.Condition(), HandBuiltModel.Literal(f.Int32, 1));
        var fallback = new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), source.Type, null), null, HandBuiltModel.Literal(f.Int32, 0));
        var choice = new SwitchExpression(HandBuiltModel.Node(), receiver, [arm, fallback], f.Int32);
        var declaration = Declare(source, f.New(1));
        var plan = Plan(declaration, new PatternHandoff(new MovingPatternSite(pattern, first, receiver, arm, arm), temporary ? receiver : source, temporary));

        using var active = LifetimeLowering.Enter(plan);
        var emitted = Emitted(temporary ? HandBuiltModel.Block(Return(choice)) : HandBuiltModel.Block(declaration, Return(choice)));

        InOrder(emitted, "case Token first:", "break;", "finally", "first.Drop();", "switch (true)", "case var _:");
        _ = Assert.Single(Regex.Matches(emitted, @"switch \(__e\d+\)"));
    }

    [Fact]
    public void AnElseRunsOnlyOnTheFailedPathAndEndsTheBindingTheConditionFilled()
    {
        var source = f.Local("source", f.Optional(f.Token), OwnershipKind.Owned);
        var binding = f.Local("binding", f.Token, OwnershipKind.Owned);
        var receiver = Ref(source);
        var pattern = new TypeTestPattern(HandBuiltModel.Node(), f.Token, binding) { MovesScrutinee = true };
        var test = new IsPatternExpression(HandBuiltModel.Node(), receiver, pattern, f.Boolean);
        var condition = new BinaryExpression(HandBuiltModel.Node(), test, BinaryOperatorKind.LogicalAnd, f.Condition(), f.Boolean);
        var branch = new IfStatement(condition, HandBuiltModel.Block(Return(f.Call(f.Risky))), HandBuiltModel.Block(Return(HandBuiltModel.Literal(f.Int32, 0))));
        var declaration = Declare(source, f.New(1));
        var plan = Plan(declaration, new PatternHandoff(new MovingPatternSite(pattern, binding, receiver, test, branch), source, Temporary: false));

        using var active = LifetimeLowering.Enter(plan);
        var emitted = Emitted(HandBuiltModel.Block(declaration, branch));
        var flag = Regex.Match(emitted, @"Token binding = default!;\s*var (?<flag>__e\d+) = false;").Groups["flag"].Value;
        Assert.NotEmpty(flag);

        InOrder(emitted, "try", "MistOwnership.Bound", "return Sink.Risky();", "else", $"if ({flag})", $"{flag} = false;", "binding.Drop();", "return 0;",
            "finally", "binding.Drop();");
        Assert.DoesNotContain("if (!__e", emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void AConjunctionsLaterOperandsTestTheBindingTheMovingOperandFilled()
    {
        var source = f.Local("source", f.Optional(f.Token), OwnershipKind.Owned);
        var binding = f.Local("binding", f.Token, OwnershipKind.Owned);
        var receiver = Ref(source);
        var pattern = new TypeTestPattern(HandBuiltModel.Node(), f.Token, binding) { MovesScrutinee = true };
        var conjunction = new ConjunctionPattern(HandBuiltModel.Node(), f.Token, [pattern, new TypeTestPattern(HandBuiltModel.Node(), f.Token, null)]);
        var test = new IsPatternExpression(HandBuiltModel.Node(), receiver, conjunction, f.Boolean);
        var branch = new IfStatement(test, HandBuiltModel.Block(Return(f.Call(f.Risky))), HandBuiltModel.Block(Return(HandBuiltModel.Literal(f.Int32, 0))));
        var declaration = Declare(source, f.New(1));
        var plan = Plan(declaration, new PatternHandoff(new MovingPatternSite(pattern, binding, receiver, test, branch), source, Temporary: false));

        using var active = LifetimeLowering.Enter(plan);
        var emitted = Emitted(HandBuiltModel.Block(declaration, branch));

        InOrder(emitted, "MistOwnership.Bound", "= true)", "(binding is Token)", "return Sink.Risky();", "else", "binding.Drop();", "return 0;");
        Assert.DoesNotContain(" and Token", emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void AnElseAfterAConditionOfSeveralGuardsIsReachedByLabelNotByAFlag()
    {
        var source = f.Local("source", f.Optional(f.Token), OwnershipKind.Owned);
        var binding = f.Local("binding", f.Token, OwnershipKind.Owned);
        var receiver = Ref(source);
        var pattern = new TypeTestPattern(HandBuiltModel.Node(), f.Token, binding) { MovesScrutinee = true };
        var test = new IsPatternExpression(HandBuiltModel.Node(), receiver, pattern, f.Boolean);
        var nothing = new Method("Nothing", f.Void, [], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        var hoisted = new IsPatternExpression(HandBuiltModel.Node(), f.Call(nothing), new CatchAllPattern(HandBuiltModel.Node(), f.Void, null), f.Boolean);
        var condition = new BinaryExpression(HandBuiltModel.Node(), test, BinaryOperatorKind.LogicalAnd, hoisted, f.Boolean);
        var branch = new IfStatement(condition, HandBuiltModel.Block(Return(f.Call(f.Risky))), HandBuiltModel.Block(Return(HandBuiltModel.Literal(f.Int32, 0))));
        var declaration = Declare(source, f.New(1));
        var plan = Plan(declaration, new PatternHandoff(new MovingPatternSite(pattern, binding, receiver, test, branch), source, Temporary: false));

        using var active = LifetimeLowering.Enter(plan);
        var emitted = Emitted(HandBuiltModel.Block(declaration, branch));
        var label = Regex.Match(emitted, @"\)\) goto (?<label>__e\d+);").Groups["label"].Value;
        Assert.NotEmpty(label);

        InOrder(emitted, "MistOwnership.Bound", $")) goto {label};", "Sink.Nothing()", $")) goto {label};", "return Sink.Risky();", $"{label}:;", "binding.Drop();", "return 0;", "finally");
        Assert.DoesNotContain("if (!__e", emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void AWhileConditionBindsAndReleasesInsideEachRound()
    {
        var source = f.Local("source", f.Optional(f.Token), OwnershipKind.Owned);
        var binding = f.Local("binding", f.Token, OwnershipKind.Owned);
        var receiver = Ref(source);
        var pattern = new TypeTestPattern(HandBuiltModel.Node(), f.Token, binding) { MovesScrutinee = true };
        var test = new IsPatternExpression(HandBuiltModel.Node(), receiver, pattern, f.Boolean);
        var loop = new WhileStatement(test, HandBuiltModel.Block(Run(f.Call(f.Risky))));
        var declaration = Declare(source, f.New(1));
        var plan = Plan(declaration, new PatternHandoff(new MovingPatternSite(pattern, binding, receiver, test, loop), source, Temporary: false));

        using var active = LifetimeLowering.Enter(plan);
        var emitted = Emitted(HandBuiltModel.Block(declaration, loop));

        InOrder(emitted, "while (true)", "try", "MistOwnership.Bound", "break;", "Sink.Risky()", "finally", "binding.Drop();", "source?.Drop();");
    }

    [Fact]
    public void AnExpressionLambdaThatBindsByMovingTakesABlockBody()
    {
        var maybe = new Method("Maybe", f.Optional(f.Token), [], new MemberModifiers { IsStatic = true, IsOwned = true }) { DeclaringType = f.Sink };
        var binding = f.Local("binding", f.Token, OwnershipKind.Owned);
        var pattern = new TypeTestPattern(HandBuiltModel.Node(), f.Token, binding) { MovesScrutinee = true };
        var receiver = f.Call(maybe);
        var test = new IsPatternExpression(HandBuiltModel.Node(), receiver, pattern, f.Boolean);
        var lambda = new LambdaExpression(HandBuiltModel.Node(), [], test, null, false, f.Model.Interner.GetOrCreateFunctionType([], f.Boolean));
        var plan = new LifetimePlan(new FlowGraphs(), new Dictionary<LocalVariable, LocalDeclarationStatement>());
        plan.Bind(new PatternHandoff(new MovingPatternSite(pattern, binding, receiver, test, test), receiver, Temporary: true));
        plan.Cover(binding);
        plan.Owe(binding);

        using var active = LifetimeLowering.Enter(plan);
        var emitted = Emitted(HandBuiltModel.Block(Declare(f.Local("ok", lambda.Type), lambda)));

        InOrder(emitted, "() =>", "{", "try", "return (MistOwnership.Taken(", "MistOwnership.Bound", "finally", "binding.Drop();", "finally", ".Drop();");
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
        var plan = new LifetimePlan(new FlowGraphs(), new Dictionary<LocalVariable, LocalDeclarationStatement>());
        plan.Bind(handoff);
        plan.Cover(binding);
        plan.Owe(binding);

        using var active = LifetimeLowering.Enter(plan);
        var emitted = Emitted(HandBuiltModel.Block(branch));

        var held = Regex.Match(emitted, @"MistOwnership\.Taken\(.*?, ref (?<flag>__e\d+)\)").Groups["flag"].Value;
        Assert.NotEmpty(held);
        InOrder(emitted, "MistOwnership.Taken(", " ?? ", "is Token", "MistOwnership.Bound", $"!({held} = false)", "= true)",
            "finally", "binding.Drop();", "finally", $"if ({held})", ".Drop();");
    }

    private static LifetimePlan Plan(LocalDeclarationStatement declaration, params PatternHandoff[] handoffs)
    {
        var plan = new LifetimePlan(new FlowGraphs(), new Dictionary<LocalVariable, LocalDeclarationStatement> { [declaration.Local] = declaration });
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