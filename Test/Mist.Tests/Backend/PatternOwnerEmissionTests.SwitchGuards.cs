using System.Text.RegularExpressions;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.Backend;

public sealed partial class PatternOwnerEmissionTests
{
    [Theory]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(1, true)]
    [InlineData(2, true)]
    public void ABindingInAWhenGuardReleasesInsideTheArmBeforeFallback(int awaits, bool alternative)
    {
        var node = HandBuiltModel.Node();
        var type = awaits > 0 ? f.DisciplinedValue("ref-struct", SubstructuralDiscipline.Relevant) : f.Shared;
        var subject = f.Call(new Method("Make", type, [], new MemberModifiers { IsStatic = true }));
        var binding = f.Local("guardValue", type);
        var pattern = new TypeTestPattern(node, type, binding);
        var test = new IsPatternExpression(node, subject, pattern, f.Boolean);
        Expression guard = new BinaryExpression(node, test, BinaryOperatorKind.LogicalAnd, f.Condition(), f.Boolean);
        if(awaits == 2)
        {
            guard = new BinaryExpression(node, awaitCheck("CheckAgain"), BinaryOperatorKind.LogicalAnd, guard, f.Boolean);
        }

        if(awaits > 0)
        {
            guard = new BinaryExpression(node, awaitCheck("Check"), alternative ? BinaryOperatorKind.LogicalOr : BinaryOperatorKind.LogicalAnd, guard, f.Boolean);
        }

        var arm = new SwitchArm(node, new CatchAllPattern(node, f.Int32, null), guard, f.Call(f.Risky));
        var fallback = new SwitchArm(node, new CatchAllPattern(node, f.Int32, null), null, HandBuiltModel.Literal(f.Int32, 0));
        var choice = new SwitchExpression(node, HandBuiltModel.Literal(f.Int32, 7), [arm, fallback], f.Int32);
        var plan = new LifetimePlan(new FlowGraphs(), new Dictionary<LocalVariable, LocalDeclarationStatement>());
        plan.Bind(new RelevantPatternLifetime(new MovingPatternSite(pattern, binding, subject, test, arm)));

        using var active = LifetimeLowering.Enter(plan);
        var emitted = Emitted(HandBuiltModel.Block(Return(choice)));

        _ = Assert.Single(Regex.Matches(emitted, @"guardValue\.Drop\(\)"));
        InOrder(emitted, "try", "Make(", "MistOwnership.Bound", "&& flag", "Sink.Risky()", "finally", "guardValue.Drop();", "case var _:");
        if(awaits == 2)
        {
            InOrder(emitted, "await Sink.Check()", "if (!", "await Sink.CheckAgain()", "guardValue = default!;", "try");
        }
        else if(awaits == 1)
        {
            InOrder(emitted, "await Sink.Check()", "guardValue = default!;", "try");
        }

        InvocationExpression awaitCheck(string name)
        {
            var definition = f.Model.Type("Task<>");
            var task = new ConstructedType(definition, [f.Boolean]);
            var call = f.Call(new Method(name, task, [], new MemberModifiers { IsStatic = true }));
            var drop = new Method("Drop", f.Boolean, [], new MemberModifiers { IsIntrinsic = true }) { DeclaringType = definition };
            return new InvocationExpression(node, new MemberAccessExpression(node, call, "Drop", f.Boolean), [], f.Boolean, drop, []);
        }
    }

    [Theory]
    [InlineData(GuardShape.None, false)]
    [InlineData(GuardShape.NestedSwitch, false)]
    [InlineData(GuardShape.NestedSwitch, true)]
    [InlineData(GuardShape.Binding, false)]
    [InlineData(GuardShape.Binding, true)]
    [InlineData(GuardShape.ProjectedAnonymous, true)]
    [InlineData(GuardShape.AnonymousBinding, true)]
    [InlineData(GuardShape.CapturedAnonymous, true)]
    [InlineData(GuardShape.Await, false)]
    [InlineData(GuardShape.CapturedAnonymousAwait, false)]
    [InlineData(GuardShape.StructReceiver, false)]
    [InlineData(GuardShape.AwaitRefSubject, false)]
    [InlineData(GuardShape.AwaitRefResult, true)]
    [InlineData(GuardShape.AwaitRefNestedResult, true)]
    [InlineData(GuardShape.AwaitRefNestedGuard, true)]
    public void RelevantPropertyPatternsShareOneSwitchDispatch(GuardShape shape, bool refCapture)
    {
        var make = new Method("Make", f.Shared, [], new MemberModifiers { IsStatic = true });
        var receiver = f.Call(make);
        var plan = new LifetimePlan(new FlowGraphs(), new Dictionary<LocalVariable, LocalDeclarationStatement>());
        var fallback = new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), f.Shared, null), null, HandBuiltModel.Literal(f.Boolean, false));
        var first = arm("first", 1);
        var nested = shape is GuardShape.AwaitRefNestedResult or GuardShape.AwaitRefNestedGuard;
        var awaits = nested || shape is GuardShape.Await or GuardShape.CapturedAnonymousAwait or GuardShape.AwaitRefSubject or GuardShape.AwaitRefResult;
        var runner = shape == GuardShape.StructReceiver ? HandBuiltModel.Struct("Runner") : null;
        var capturedType = new AnonymousType(["Flag"], [f.Boolean]);
        var capturedAnonymous = shape is GuardShape.CapturedAnonymous or GuardShape.CapturedAnonymousAwait ? f.Local("capturedShape", capturedType) : null;
        var guard = shape == GuardShape.None ? null : guardSwitch();
        var reported = capturedAnonymous ?? (shape is GuardShape.Binding or GuardShape.ProjectedAnonymous or GuardShape.AnonymousBinding || awaits
            ? f.Local("reported", guard!.Type) : null);
        if(capturedAnonymous is not null)
        {
            var value = new AnonymousObjectExpression(HandBuiltModel.Node(), [f.Condition()], capturedType);
            var binding = new CatchAllPattern(HandBuiltModel.Node(), capturedType, capturedAnonymous);
            var test = new IsPatternExpression(HandBuiltModel.Node(), value, binding, f.Boolean);
            guard = new BinaryExpression(HandBuiltModel.Node(), test, BinaryOperatorKind.LogicalAnd, guard!, f.Boolean);
        }
        else if(reported is not null)
        {
            Pattern binding = shape == GuardShape.AnonymousBinding
                ? new CatchAllPattern(HandBuiltModel.Node(), reported.Type, reported)
                : new TypeTestPattern(HandBuiltModel.Node(), f.Boolean, reported);
            var test = new IsPatternExpression(HandBuiltModel.Node(), guard!, binding, f.Boolean);
            guard = new BinaryExpression(HandBuiltModel.Node(), test, BinaryOperatorKind.LogicalAnd, readReported(reported), f.Boolean);
        }

        var second = arm("second", 2, guard, reported);
        var choice = new SwitchExpression(HandBuiltModel.Node(), receiver, [first, second, fallback], f.Boolean);

        using var active = LifetimeLowering.Enter(plan);
        var body = HandBuiltModel.Block(Return(choice));
        var emitted = runner is null ? Emitted(body) : EmittedMethod(new Method("Run", f.Boolean, [], default) { Body = body }, runner);

        if(nested)
        {
            Assert.Equal(2, Regex.Matches(emitted, @"switch \(").Count);
            _ = Assert.Single(Regex.Matches(emitted, @"switch \{"));
            var helper = Regex.Match(emitted, @"Task<bool> (?<name>__e\d+)\(ref bool __e\d+\)");
            Assert.True(helper.Success, emitted);
            var release = Regex.Match(emitted, @"var (?<flag>__e\d+) = 0;\s*Shared (?<slot>__e\d+) = default!;");
            Assert.True(release.Success, emitted);
            var name = helper.Groups["name"].Value;
            var flag = release.Groups["flag"].Value;
            var slot = release.Groups["slot"].Value;
            InOrder(emitted, helper.Value, "case Shared leaf:", "finally", "leaf.Drop();", "return Sink.Fetch(",
                release.Value, "case Shared first and { Probe: 1 }:", "and { Probe: 2 } when ",
                "switch { Shared ", $"({flag} = 1) == 1", $"await {name}(ref captured)",
                $"ref {flag}, ref {slot}", "is bool reported", " = reported;", "finally", $"{slot}.Drop();");
        }
        else if(shape == GuardShape.AwaitRefResult)
        {
            _ = Assert.Single(Regex.Matches(emitted, @"switch \("));
            var release = Regex.Match(emitted, @"var (?<flag>__e\d+) = 0;\s*Shared (?<slot>__e\d+) = default!;");
            var capturedName = Regex.Match(emitted, @"switch \{ Shared (?<name>__e\d+) => ");
            Assert.True(release.Success && capturedName.Success, emitted);
            var slot = release.Groups["slot"].Value;
            var flag = release.Groups["flag"].Value;
            InOrder(emitted, release.Value, "active = 0;", "value.Drop();", "try", "switch (", "and { Probe: 2 } when ",
                capturedName.Value, $"{slot} = {capturedName.Groups["name"].Value}", $"({flag} = 1) == 1", "await Sink.Fetch(captured)",
                $"ref {flag}, ref {slot}", "is bool reported", " = reported;", "finally", $"if ({flag} == 1)", $"{slot}.Drop();");
        }
        else if(runner is not null)
        {
            Assert.Equal(2, Regex.Matches(emitted, @"switch \(").Count);
            var method = Regex.Match(emitted, @"bool (?<method>__e\d+)\(ref Runner (?<receiver>__e\d+)\)");
            Assert.True(method.Success, emitted);
            InOrder(emitted, method.Value, "switch (", "case Shared inner:", $"{method.Groups["receiver"].Value}.Flag", "inner.Drop();",
                "switch (", "case Shared first and { Probe: 1 }:", "and { Probe: 2 } when ", $"{method.Groups["method"].Value}(ref this)");
        }
        else if(capturedAnonymous is not null || awaits)
        {
            Assert.Equal(2, Regex.Matches(emitted, @"switch \(").Count);
            var helper = Regex.Match(emitted, @"static (?<type>__e\d+) (?<name>__e\d+)<\k<type>>\(\k<type> evaluate\)");
            Assert.True(helper.Success, emitted);
            var name = helper.Groups["name"].Value;
            var invocation = shape == GuardShape.AwaitRefSubject ? "})(Sink.Capture(captured)))" : refCapture ? "})(ref captured)" : "})())";
            var armResult = capturedAnonymous is null ? "reported" : "capturedShape.Flag";
            InOrder(emitted, helper.Value, "switch (", "case Shared first and { Probe: 1 }:", "and { Probe: 2 } when ",
                capturedAnonymous is null ? $"(await {name}(async " : "is var capturedShape && ", "switch (", "case Shared inner:",
                capturedAnonymous is null ? "await Sink.Fetch(" : "capturedShape.Flag", "inner.Drop();",
                invocation, $" = {armResult};", "case var _:");
        }
        else if(guard is not null)
        {
            Assert.Equal(2, Regex.Matches(emitted, @"switch \(").Count);
            var signature = shape == GuardShape.AnonymousBinding ? @"var (?<name>__e\d+) = \(" : @"bool (?<name>__e\d+)\(";
            var method = Regex.Match(emitted, signature + @"(?<parameter>ref bool __e\d+)?\)");
            Assert.True(method.Success, emitted);
            Assert.Equal(refCapture, method.Groups["parameter"].Success);
            var name = method.Groups["name"].Value;
            var argument = refCapture ? "ref captured" : "";
            InOrder(emitted, method.Value, "switch (", "case Shared inner:", "inner.Drop();", "switch (", "Make(",
                "case Shared first and { Probe: 1 }:", "first.Drop();", "and { Probe: 2 } when ", $"{name}({argument})");

            if(reported is not null)
            {
                var designation = shape == GuardShape.AnonymousBinding ? "var reported" : "bool reported";
                var read = shape == GuardShape.AnonymousBinding ? "reported.Flag" : "reported";
                InOrder(emitted, "and { Probe: 2 } when ", $"{name}({argument})", $"is {designation}", $"&& {read}", $" = {read};", "case var _:");
            }
            else
            {
                InOrder(emitted, $"{name}({argument})", "case var _:");
            }
        }
        else
        {
            _ = Assert.Single(Regex.Matches(emitted, @"switch \("));
            _ = Assert.Single(Regex.Matches(emitted, @"Make\("));
            InOrder(emitted, "switch (", "Make(", "case Shared first and { Probe: 1 }:", "finally", "first.Drop();",
                "case Shared second and { Probe: 2 }:", "finally", "second.Drop();", "case var _:");
        }

        SwitchArm arm(string name, int value, Expression? guard = null, LocalVariable? reported = null)
        {
            var binding = f.Local(name, f.Shared);
            var type = new TypeTestPattern(HandBuiltModel.Node(), f.Shared, binding);
            var constant = HandBuiltModel.Literal(f.Int32, value);
            var comparison = new ComparisonPattern(HandBuiltModel.Node(), f.Int32, ComparisonKind.Equal, constant);
            var property = new PropertyPattern(HandBuiltModel.Node(), f.Shared,
                [new PropertySubpattern(HandBuiltModel.Node(), "Probe", comparison, f.Int32, new NotFoundResult())]);
            var pattern = new ConjunctionPattern(HandBuiltModel.Node(), f.Shared, [type, property]);
            var result = new SwitchArm(HandBuiltModel.Node(), pattern, guard,
                reported is null ? HandBuiltModel.Literal(f.Boolean, true) : readReported(reported));
            plan.Bind(new RelevantPatternLifetime(new MovingPatternSite(type, binding, receiver, result, result)));
            return result;
        }

        Expression guardSwitch()
        {
            var captured = new LocalVariable("captured", f.Boolean) { IsRef = true };
            var capture = new Method("Capture", f.Shared, [new Parameter("flag", f.Boolean)], new MemberModifiers { IsStatic = true });
            var subject = shape == GuardShape.AwaitRefSubject ? f.Call(capture, Ref(captured)) : f.Call(make);
            var binding = f.Local("inner", f.Shared);
            var pattern = new TypeTestPattern(HandBuiltModel.Node(), f.Shared, binding);
            var result = refCapture ? (Expression)Ref(captured) : HandBuiltModel.Literal(f.Boolean, true);
            if(runner is not null)
            {
                result = new FieldReferenceExpression(HandBuiltModel.Node(), new Field("Flag", f.Boolean, OwnershipKind.Unrestricted, default) { DeclaringType = runner });
            }

            if(capturedAnonymous is not null)
            {
                result = new BinaryExpression(HandBuiltModel.Node(), readFlag(Ref(capturedAnonymous)), BinaryOperatorKind.LogicalAnd, result, f.Boolean);
            }

            if(nested)
            {
                var leafSubject = f.Call(make);
                var leaf = f.Local("leaf", f.Shared);
                var leafPattern = new TypeTestPattern(HandBuiltModel.Node(), f.Shared, leaf);
                var leafArm = new SwitchArm(HandBuiltModel.Node(), leafPattern, null, result);
                plan.Bind(new RelevantPatternLifetime(new MovingPatternSite(leafPattern, leaf, leafSubject, leafArm, leafArm)));
                result = new SwitchExpression(HandBuiltModel.Node(), leafSubject, [leafArm], f.Boolean);
            }

            if(awaits)
            {
                var definition = f.Model.Type("Task<>");
                definition.TypeParametersList.Add(new TypeParameter("T", 0, definition.Scope, definition));
                var task = f.Model.Interner.GetOrCreateConstructedType(definition, [f.Boolean]);
                var fetch = new Method("Fetch", task, [new Parameter("flag", f.Boolean)], new MemberModifiers { IsAsync = true, IsStatic = true });
                var drop = new Method("Drop", f.Boolean, [], new MemberModifiers { IsIntrinsic = true }) { DeclaringType = definition };
                var access = new MemberAccessExpression(HandBuiltModel.Node(), f.Call(fetch, result), "Drop", f.Boolean);
                result = new InvocationExpression(HandBuiltModel.Node(), access, [], f.Boolean, drop, []);
            }

            if(shape is GuardShape.ProjectedAnonymous or GuardShape.AnonymousBinding)
            {
                result = new AnonymousObjectExpression(HandBuiltModel.Node(), [result], new AnonymousType(["Flag"], [f.Boolean]));
            }

            var inner = shape == GuardShape.AwaitRefNestedGuard
                ? new SwitchArm(HandBuiltModel.Node(), pattern, result, HandBuiltModel.Literal(f.Boolean, true))
                : new SwitchArm(HandBuiltModel.Node(), pattern, null, result);
            plan.Bind(new RelevantPatternLifetime(new MovingPatternSite(pattern, binding, subject, inner, inner)));
            var choice = new SwitchExpression(HandBuiltModel.Node(), subject, [inner], result.Type);
            return shape == GuardShape.ProjectedAnonymous ? readFlag(choice) : choice;
        }

        Expression readReported(LocalVariable local)
        {
            var reference = Ref(local);
            return local.Type is AnonymousType ? readFlag(reference) : reference;
        }

        MemberAccessExpression readFlag(Expression receiver)
        {
            return new MemberAccessExpression(HandBuiltModel.Node(), receiver, "Flag", f.Boolean);
        }

    }

    public enum GuardShape
    {
        None,
        NestedSwitch,
        Binding,
        ProjectedAnonymous,
        AnonymousBinding,
        CapturedAnonymous,
        Await,
        CapturedAnonymousAwait,
        StructReceiver,
        AwaitRefSubject,
        AwaitRefResult,
        AwaitRefNestedResult,
        AwaitRefNestedGuard,
    }
}