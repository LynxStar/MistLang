using System.Text.RegularExpressions;
using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.ProgramAnalysis;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class UnitHoistingEmissionTests
{
    [Theory]
    [InlineData(UnitHoistingScenario.CallArgument, "global::Probe.Log.F();\nstring called = global::Probe.Log.G(global::Standard.Void.Instance, global::Probe.Log.H());")]
    [InlineData(UnitHoistingScenario.InterpolatedHole, "global::Probe.Log.F();\nstring hole = global::System.FormattableString.Invariant($\"hole={(global::Standard.Void.Instance)} {(global::Probe.Log.H())}\");")]
    [InlineData(UnitHoistingScenario.AssignedUnit, "global::Probe.Log.F();\nunit = global::Standard.Void.Instance;")]
    [InlineData(UnitHoistingScenario.LocalRead, "global::Probe.Log.F();\nstring read = global::Probe.Log.Read(seen, global::Standard.Void.Instance);")]
    public void ACallYieldingNothingAsAValue_RunsAheadOfItsStatementWithTheUnitInItsPlace(UnitHoistingScenario scenario, string expected)
    {
        Assert.Contains(expected, EmitRun(scenario, out _));
    }

    [Theory]
    [InlineData(UnitHoistingScenario.EarlierCall, "int __e1 = global::Probe.Log.K();\nglobal::Probe.Log.F();\nstring ordered = global::Probe.Log.G3(__e1, global::Standard.Void.Instance, global::Probe.Log.H());")]
    [InlineData(UnitHoistingScenario.EarlierField, "string __e1 = global::Probe.Log.Trail;\nglobal::Probe.Log.F();\nstring read = global::Probe.Log.Read(__e1, global::Standard.Void.Instance);")]
    public void AnOperandEvaluatedBeforeTheCall_IsStoredAheadOfIt(UnitHoistingScenario scenario, string expected)
    {
        Assert.Contains(expected, EmitRun(scenario, out _));
    }

    [Theory]
    [InlineData(UnitHoistingScenario.FieldReceiver, "global::Probe.Log __e1 = global::Probe.Log.Make();\nglobal::Probe.Log.F();\n__e1.Pt.Name = global::Probe.Log.Show(global::Standard.Void.Instance);")]
    [InlineData(UnitHoistingScenario.ReferenceArgument, "int __e1 = global::Probe.Log.K();\nglobal::Probe.Log.F();\nglobal::Probe.Log.Bump(ref slots[__e1], global::Standard.Void.Instance);")]
    [InlineData(UnitHoistingScenario.ValueReceiver, "global::Probe.Spot __e1 = global::Probe.Log.MakeSpot();\nglobal::Probe.Log.F();\nstring text = __e1.Describe(global::Standard.Void.Instance);")]
    public void AReceiverOrReferenceArgument_IsStoredAheadOfTheCallAsCSharpWouldReadIt(UnitHoistingScenario scenario, string expected)
    {
        Assert.Contains(expected, EmitRun(scenario, out _));
    }

    [Fact]
    public void ALoopCondition_RunsItsCallOnEveryIteration()
    {
        Assert.Contains(
            "while (true)\n{\nglobal::Probe.Log.F();\nif (!(global::Probe.Log.Below(global::Standard.Void.Instance, 2)))\n{\nbreak;\n}",
            EmitRun(UnitHoistingScenario.WhileCondition, out _));
    }

    [Fact]
    public void AnElseIfCondition_RunsItsCallInsideTheElse()
    {
        Assert.Contains(
            "else\n{\nglobal::Probe.Log.F();\nif (global::Probe.Log.Check(global::Standard.Void.Instance))",
            EmitRun(UnitHoistingScenario.ElseIfCondition, out _));
    }

    [Fact]
    public void ACallYieldingAUnitValue_IsNeitherHoistedNorRefused()
    {
        var emitted = EmitRun(UnitHoistingScenario.GenericUnitResult, out var diagnostics);

        Assert.Empty(diagnostics);
        Assert.Contains("bool checkedIt = flag && global::Probe.Log.Check(global::Probe.Log.Echo<global::Standard.Void>(global::Standard.Void.Instance));", emitted);
    }

    [Theory]
    [InlineData(
        UnitHoistingScenario.LogicalAnd,
        "bool __e1 = false;\nif (flag)\n{\nglobal::Probe.Log.F();\nif (global::Probe.Log.Check(global::Standard.Void.Instance))\n{\n__e1 = true;\n}\n}\nbool held = __e1;")]
    [InlineData(
        UnitHoistingScenario.LogicalOr,
        "bool __e1 = true;\nif (!(flag))\n{\nglobal::Probe.Log.F();\nif (!(global::Probe.Log.Check(global::Standard.Void.Instance)))\n{\n__e1 = false;\n}\n}\nbool held = __e1;")]
    [InlineData(
        UnitHoistingScenario.CoalescedValue,
        "string __e1;\nif (none is { } __e2)\n{\n__e1 = __e2;\n}\nelse\n{\nglobal::Probe.Log.F();\n__e1 = global::Probe.Log.Show(global::Standard.Void.Instance);\n}\nstring text = __e1;")]
    [InlineData(
        UnitHoistingScenario.CoalescingAssignment,
        "if (none is null)\n{\nglobal::Probe.Log.F();\nnone = global::Probe.Log.Show(global::Standard.Void.Instance);\n}")]
    [InlineData(
        UnitHoistingScenario.ConditionalReceiver,
        "string? __e1 = default;\nif (maybe is not null)\n{\nglobal::Probe.Log.F();\n__e1 = maybe?.Take(global::Standard.Void.Instance);\n}\nstring? taken = __e1;")]
    [InlineData(
        UnitHoistingScenario.SwitchArm,
        "string __e1;\nswitch (one)\n{\ncase 1:\n{\nglobal::Probe.Log.F();\n__e1 = global::Probe.Log.Show(global::Standard.Void.Instance);\nbreak;\n}\ncase var _:\n{\n__e1 = \"none\";\nbreak;\n}\ndefault:\nthrow new global::System.Runtime.CompilerServices.SwitchExpressionException();\n}\nstring text = __e1;")]
    public void ACallUnderAnOperandThatMayNotRun_RunsInsideTheBranchThatRunsTheOperand(UnitHoistingScenario scenario, string expected)
    {
        var emitted = EmitRun(scenario, out var diagnostics);

        Assert.Empty(diagnostics);
        Assert.Contains(expected, emitted);
    }

    [Fact]
    public void AConditionalAccessReceiver_IsStoredOnceAheadOfItsTest()
    {
        Assert.Contains(
            "global::Probe.Log? __e1 = global::Probe.Log.Maybe();\nstring? __e2 = default;\nif (__e1 is not null)\n{\nglobal::Probe.Log.F();\n__e2 = __e1?.Take(global::Standard.Void.Instance);\n}",
            EmitRun(UnitHoistingScenario.ConditionalFactory, out _));
    }

    [Theory]
    [InlineData(
        UnitHoistingScenario.ConditionalAssignment,
        "global::Probe.Log? __e1 = sink;\nif (__e1 is not null)\n{\nglobal::Probe.Log.F();\n__e1?.Opt = global::Probe.Log.Show(global::Standard.Void.Instance);\n}")]
    [InlineData(
        UnitHoistingScenario.ConditionalAssignmentValue,
        "global::Probe.Log? __e1 = global::Probe.Log.Maybe();\nstring? __e2 = default;\nif (__e1 is not null)\n{\nglobal::Probe.Log.F();\n__e2 = __e1?.Opt = global::Probe.Log.Show(global::Standard.Void.Instance);\n}\nstring? stored = __e2;")]
    public void AConditionalAssignmentRunsItsValueAfterCapturingAndTestingTheReceiver(UnitHoistingScenario scenario, string expected)
    {
        Assert.Contains(expected, EmitRun(scenario, out var diagnostics));
        Assert.Empty(diagnostics);
    }

    [Theory]
    [InlineData(
        UnitHoistingScenario.ConditionalCoalescingAssignment,
        "if (sink is { } __e1)\n{\nif (__e1.Opt is null)\n{\nglobal::Probe.Log.F();\n__e1.Opt = global::Probe.Log.Show(global::Standard.Void.Instance);\n}\n}")]
    [InlineData(
        UnitHoistingScenario.ConditionalCoalescingAssignmentReceiver,
        "global::Probe.Log? __e1 = global::Probe.Log.Maybe();\nif (__e1 is { } __e2)\n{\nif (__e2.Opt is null)\n{\nglobal::Probe.Log.F();\n__e2.Opt = global::Probe.Log.Show(global::Standard.Void.Instance);\n}\n}")]
    public void AMemberCoalescingAssignmentRunsItsValueOnlyAfterBothChecks(UnitHoistingScenario scenario, string expected)
    {
        Assert.Contains(expected, EmitRun(scenario, out var diagnostics));
        Assert.Empty(diagnostics);
    }

    [Theory]
    [InlineData(UnitHoistingScenario.ConditionalCoalescingAssignmentValueType)]
    [InlineData(UnitHoistingScenario.ConditionalCoalescingAssignmentOptionalValueType)]
    public void AConditionalCoalescingGuardTestsTheLiftedValueOfTheMember(UnitHoistingScenario scenario)
    {
        Assert.Contains("global::Probe.Log? __e1 = global::Probe.Log.Maybe();\nif (__e1 is { } __e2)\n{\nif ((int?)__e2.Count is null)\n{\nglobal::Probe.Log.F();\n__e2.Count = global::Probe.Log.Next(global::Standard.Void.Instance, 7);\n}\n}",
            EmitRun(scenario, out var diagnostics));
        Assert.Empty(diagnostics);
    }

    [Fact]
    public void AConditionalCoalescingStoreOnAnOptionalStructRetainsTheOriginalTarget()
    {
        var emitted = EmitRun(UnitHoistingScenario.ConditionalCoalescingAssignmentStructReceiver, out var diagnostics);
        Assert.Contains("if (location is not null)\n{\nglobal::Probe.Log.F();\nlocation?.Count ??= global::Probe.Log.Next(global::Standard.Void.Instance, 7);\n}", emitted);
        Assert.Empty(diagnostics);
    }

    [Fact]
    public void ACoalescingAssignment_StoresWhatItsTargetIsMadeOf()
    {
        Assert.Contains(
            "global::Probe.Log __e1 = global::Probe.Log.Make();\nif (__e1.Opt is null)\n{\nglobal::Probe.Log.F();\n__e1.Opt = global::Probe.Log.Show(global::Standard.Void.Instance);\n}",
            EmitRun(UnitHoistingScenario.CoalescingReceiver, out _));
    }

    [Fact]
    public void AConditionBindingAPatternVariable_NestsItsGuardsSoTheBodyStillReadsIt()
    {
        Assert.Contains(
            "bool __e1 = false;\nif (o is global::Probe.Log l)\n{\nglobal::Probe.Log.F();\nif (l.Has(global::Standard.Void.Instance))\n{\n__e1 = true;\nl.Poke(global::Standard.Void.Instance);\n}\n}\nif (!__e1)\n{\nglobal::Probe.Log.F();\n}",
            EmitRun(UnitHoistingScenario.PatternIf, out _));
    }

    [Fact]
    public void ALoopConditionBindingAPatternVariable_BreaksOneGuardAtATime()
    {
        Assert.Contains(
            "while (true)\n{\nif (!(global::Probe.Log.Maybe() is global::Probe.Log l))\n{\nbreak;\n}\n\nglobal::Probe.Log.F();\nif (!(l.Has(global::Standard.Void.Instance)))\n{\nbreak;\n}\n\nl.Poke(global::Standard.Void.Instance);\n}",
            EmitRun(UnitHoistingScenario.PatternWhile, out _));
    }

    [Theory]
    [InlineData(
        UnitHoistingScenario.ForCondition,
        "{\nint i = 0;\nwhile (true)\n{\nglobal::Probe.Log.F();\nif (!(global::Probe.Log.Below(global::Standard.Void.Instance, i)))\n{\nbreak;\n}\n\n{\n}\ni = i + 1;\n}\n}")]
    [InlineData(
        UnitHoistingScenario.ForIterator,
        "{\nint i = 0;\nwhile (true)\n{\nif (!(i < 2))\n{\nbreak;\n}\n\n{\n}\nglobal::Probe.Log.F();\ni = global::Probe.Log.Next(global::Standard.Void.Instance, i);\n}\n}")]
    public void AForLoopWhoseClauseNeedsStatements_RunsEachClauseWhereTheForWould(UnitHoistingScenario scenario, string expected)
    {
        Assert.Contains(expected, EmitRun(scenario, out _));
    }

    [Theory]
    [InlineData(
        UnitHoistingScenario.ExpressionLambda,
        "global::System.Func<string> fn = () =>\n{\nglobal::Probe.Log.F();\nreturn global::Probe.Log.Show(global::Standard.Void.Instance);\n}")]
    [InlineData(
        UnitHoistingScenario.ConditionalLambda,
        "global::System.Action act = () =>\n{\nif (maybe is not null)\n{\nglobal::Probe.Log.F();\nmaybe?.Poke(global::Standard.Void.Instance);\n}\n}")]
    public void AnExpressionLambda_TakesABlockToRunItsStatementsIn(UnitHoistingScenario scenario, string expected)
    {
        Assert.Contains(expected, EmitRun(scenario, out _));
    }

    [Fact]
    public void AnExpressionBodiedGetter_TakesABlockToRunItsStatementsIn()
    {
        Assert.Contains(
            "public string Shown\n{\nget\n{\nglobal::Probe.Log.F();\nreturn global::Probe.Log.Show(global::Standard.Void.Instance);\n}\n}",
            EmitType("Hosts"));
    }

    [Fact]
    public void AnInitializer_RunsItsStatementsInAStaticMethodCalledInItsPlace()
    {
        var emitted = EmitType("Hosts");

        Assert.Contains("public static string Seeded = __InitializeSeeded();", emitted);
        Assert.Contains("private static string __InitializeSeeded()\n{\nglobal::Probe.Log.F();\nreturn global::Probe.Log.Show(global::Standard.Void.Instance);\n}", emitted);
        Assert.Contains("public string Held { get; } = __InitializeHeld();", emitted);
        Assert.Contains("private static string __InitializeHeld()\n{\nglobal::Probe.Log.F();\nreturn global::Probe.Log.Show(global::Standard.Void.Instance);\n}", emitted);
    }

    [Fact]
    public void AChainedArgument_RunsItsStatementsInAStaticMethodTakingTheParametersItReads()
    {
        var emitted = EmitType("Hosts");
        var call = Regex.Match(emitted, @"public Hosts\(int n\) : base\((__ChainArgument\d+)\(n\)\)");

        Assert.True(call.Success, emitted);
        Assert.Contains(
            $"private static string {call.Groups[1].Value}(int n)\n{{\nglobal::Probe.Log.F();\nreturn global::Probe.Log.G(global::Standard.Void.Instance, n);\n}}",
            emitted);
    }

    [Theory]
    [InlineData(ConstructorChainKind.Base, "base")]
    [InlineData(ConstructorChainKind.This, "this")]
    public void AChainedBorrowTakesTheAddressOfOneHostedResult(ConstructorChainKind kind, string target)
    {
        var owner = (ClassType)new UnitHoistingFixture().Hosts();
        var original = Assert.Single(owner.ConstructorsList);
        var open = LendingConventionTests.Type("owned type parameter");
        var borrower = new Constructor("Target", owner, [LendingConventionTests.Declared(open, "borrowed")], default);
        var constructor = new Constructor("Hosts", owner, original.ParametersList, original.Modifiers)
        {
            DeclaringType = owner,
            ChainKind = kind,
            ChainedConstructor = borrower,
            ChainParameterTypes = original.ChainParameterTypes,
            ChainArgumentsList = { Assert.Single(original.ChainArgumentsList) },
        };
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        ConstructorEmitter.Emit(constructor, owner, writer, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        var emitted = Normalize(writer.ToString());
        Assert.Matches($@": {target}\(ref \(new string\[\] \{{ __ChainArgument\d+\(n\) \}}\)\[0\]\)", emitted);
        Assert.Equal(1, Regex.Count(emitted, @"Probe\.Log\.F\(\);"));
    }

    [Theory]
    [InlineData(UnitHoistingScenario.SwitchGuard, "guard")]
    [InlineData(UnitHoistingScenario.NegatedPattern, "pattern variable")]
    public void ACallWithNowhereToRunAsAStatement_IsRefused(UnitHoistingScenario scenario, string reason)
    {
        var emitted = EmitRun(scenario, out var diagnostics);
        var refusal = Assert.Single(diagnostics);

        Assert.Equal("MIST0024", refusal.Number.Value);
        Assert.Contains(reason, refusal.Message);
        Assert.DoesNotContain("global::Probe.Log.F();", emitted);
    }

    private static string EmitRun(UnitHoistingScenario scenario, out List<Diagnostic> emitDiagnostics)
    {
        var fixture = new UnitHoistingFixture();
        var diagnostics = new DiagnosticBag(PipelineStage.Backend);
        var writer = new CSharpWriter();
        BodyEmitter.ResetTemporaries();
        BodyEmitter.EmitBlock(fixture.Block(scenario), writer, diagnostics);
        emitDiagnostics = [.. diagnostics.ToImmutableArray().Where(d => d.Severity == DiagnosticSeverity.Error)];
        return Normalize(writer.ToString());
    }

    private static string EmitType(string name)
    {
        Assert.Equal("Hosts", name);
        var fixture = new UnitHoistingFixture();
        var diagnostics = new DiagnosticBag(PipelineStage.Backend);
        var writer = new CSharpWriter();
        BodyEmitter.ResetTemporaries();
        TypeEmitter.EmitTypeBody(fixture.Hosts(), ConstraintClosureMap.Build(fixture.Model, diagnostics), fixture.Model.VariadicUses, writer, diagnostics);
        Assert.Empty(diagnostics.ToImmutableArray());
        return Normalize(writer.ToString());
    }

    private static string Normalize(string source)
    {
        return string.Join("\n", source.ReplaceLineEndings("\n").Split('\n').Select(line => line.Trim()));
    }
}