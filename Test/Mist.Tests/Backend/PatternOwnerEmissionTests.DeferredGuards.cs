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
    [InlineData(MemberPattern.None, false, false)]
    [InlineData(MemberPattern.Capture, false, false)]
    [InlineData(MemberPattern.None, true, false)]
    [InlineData(MemberPattern.CaptureAndRetest, false, false)]
    [InlineData(MemberPattern.CompareAndRetest, true, false)]
    [InlineData(MemberPattern.CaptureAndRetest, true, false)]
    [InlineData(MemberPattern.CaptureAndRetest, true, true)]
    public void LaterGuardAwaitsOutsideStackOnlyPatternCleanup(MemberPattern memberPattern, bool rebinds, bool awaitsAgain)
    {
        var type = f.DisciplinedValue("ref-struct", SubstructuralDiscipline.Relevant);
        var subject = f.Call(new Method("Make", type, [], new MemberModifiers { IsStatic = true }));
        var plan = new LifetimePlan(new FlowGraphs(), new Dictionary<LocalVariable, LocalDeclarationStatement>());
        var arms = new List<SwitchArm> { bindingArm("first") };
        if(rebinds)
        {
            arms.Add(bindingArm("second"));
        }

        var definition = f.Model.Type("Task<>");
        var task = new ConstructedType(definition, [f.Boolean]);
        var check = new Method("CheckAsync", task, [new Parameter("flag", f.Boolean)], new MemberModifiers { IsStatic = true });
        var drop = new Method("Drop", f.Boolean, [], new MemberModifiers { IsIntrinsic = true }) { DeclaringType = definition };
        var flag = f.Local("flag", f.Boolean);
        var literal = HandBuiltModel.Literal(f.Boolean, true);
        var compares = memberPattern == MemberPattern.CompareAndRetest;
        Pattern fieldTest = compares
            ? new ComparisonPattern(HandBuiltModel.Node(), f.Boolean, ComparisonKind.Equal, literal)
            : new CatchAllPattern(HandBuiltModel.Node(), f.Boolean, flag);
        Pattern test = memberPattern != MemberPattern.None
            ? property(fieldTest)
            : new CatchAllPattern(HandBuiltModel.Node(), type, null);
        var argument = memberPattern is MemberPattern.Capture or MemberPattern.CaptureAndRetest ? (Expression)Ref(flag) : literal;
        arms.Add(new SwitchArm(HandBuiltModel.Node(), test, awaitCheck(check, argument), argument));
        var retestsProperty = memberPattern is MemberPattern.CompareAndRetest or MemberPattern.CaptureAndRetest;
        if(retestsProperty)
        {
            var comparison = new ComparisonPattern(HandBuiltModel.Node(), f.Boolean, ComparisonKind.Equal, literal);
            var checkAgain = new Method("CheckAgainAsync", task, [new Parameter("flag", f.Boolean)], new MemberModifiers { IsStatic = true });
            arms.Add(new SwitchArm(HandBuiltModel.Node(), property(comparison), awaitsAgain ? awaitCheck(checkAgain, literal) : null, literal));
        }

        arms.Add(new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), type, null),
            null, HandBuiltModel.Literal(f.Boolean, false)));
        var choice = new SwitchExpression(HandBuiltModel.Node(), subject, arms, f.Boolean);

        using var active = LifetimeLowering.Enter(plan);
        var emitted = Emitted(HandBuiltModel.Block(Return(choice)));
        _ = Assert.Single(Regex.Matches(emitted, @"switch \([^\n]*Make\("));
        InOrder(emitted, "finally", ".Drop();", "switch (", "when await Sink.CheckAsync(");
        Assert.DoesNotContain("finally", emitted[emitted.IndexOf("when await Sink.CheckAsync(", StringComparison.Ordinal)..]);
        if(retestsProperty)
        {
            var projected = Regex.Match(emitted, @"case \{ Flag: var (?<capture>__e\d+) \}:\s*\{\s*(?<saved>__e\d+) = \k<capture>;");
            Assert.True(projected.Success, emitted);
            _ = Assert.Single(Regex.Matches(emitted, @"\{ Flag:"));
            var saved = projected.Groups["saved"].Value;
            var lastCase = awaitsAgain ? "case true when await Sink.CheckAgainAsync(true):" : "case true:";
            if(compares)
            {
                InOrder(emitted, projected.Value, "goto ", "finally", $"switch ({saved})", "case true when await Sink.CheckAsync(true):", lastCase);
            }
            else
            {
                InOrder(emitted, projected.Value, "goto ", "finally", $"switch ({saved})", "case var flag when await Sink.CheckAsync(flag):",
                    " = flag;", lastCase);
            }
        }
        else if(memberPattern == MemberPattern.Capture)
        {
            var copy = Regex.Match(emitted, @"(?<saved>__e\d+) = flag;");
            Assert.True(copy.Success, emitted);
            var saved = copy.Groups["saved"].Value;
            InOrder(emitted, "case { Flag: var flag }:", copy.Value, "goto ", "finally", $"when await Sink.CheckAsync({saved})", $" = {saved};");
        }

        PropertyPattern property(Pattern test)
        {
            return new PropertyPattern(HandBuiltModel.Node(), type,
                [new PropertySubpattern(HandBuiltModel.Node(), "Flag", test, f.Boolean, new NotFoundResult())]);
        }

        InvocationExpression awaitCheck(Method method, Expression value)
        {
            var access = new MemberAccessExpression(HandBuiltModel.Node(), f.Call(method, value), "Drop", f.Boolean);
            return new InvocationExpression(HandBuiltModel.Node(), access, [], f.Boolean, drop, []);
        }

        SwitchArm bindingArm(string name)
        {
            var binding = f.Local(name, type);
            var pattern = new TypeTestPattern(HandBuiltModel.Node(), type, binding);
            var arm = new SwitchArm(HandBuiltModel.Node(), pattern, f.Condition(), HandBuiltModel.Literal(f.Boolean, true));
            plan.Bind(new RelevantPatternLifetime(new MovingPatternSite(pattern, binding, subject, arm, arm)));
            return arm;
        }
    }

    public enum MemberPattern
    {
        None,
        Capture,
        CaptureAndRetest,
        CompareAndRetest,
    }

    [Theory]
    [InlineData(ProjectedPattern.ConjunctionInGuardedArm, "> 6 and < 8 when await Sink.CheckAsync(7):", "7:")]
    [InlineData(ProjectedPattern.NegatedMember, "var id when await Sink.CheckAsync(id):", "not 8:")]
    [InlineData(ProjectedPattern.DisjunctiveMember, "var id when await Sink.CheckAsync(id):", "1 or 7:")]
    [InlineData(ProjectedPattern.TypedProperty, "var id when await Sink.CheckAsync(id):", "7:")]
    [InlineData(ProjectedPattern.CompoundReceiver, "var id when await Sink.CheckAsync(id):", "not 8 and (1 or 7):")]
    [InlineData(ProjectedPattern.SharedNestedGetter, "{ Id: var id } when await Sink.CheckAsync(id):", "{ Id: 7 }:")]
    [InlineData(ProjectedPattern.DeferredNestedGetter, "{ Id: var id } when await Sink.CheckAsync(id):", "{ Next: 7 }:")]
    public void SharedMemberPatternsUseTheCapturedValueAfterStackOnlyCleanup(ProjectedPattern form, string guardedCase, string laterCase)
    {
        var node = HandBuiltModel.Node();
        var type = f.DisciplinedValue("ref-struct", SubstructuralDiscipline.Relevant);
        var subject = f.Call(new Method("Make", type, [], new MemberModifiers { IsStatic = true }));
        var binding = f.Local("resource", type);
        var named = new TypeTestPattern(node, type, binding);
        var first = new SwitchArm(node, named, f.Condition(), number(0));
        var capture = f.Local("id", f.Int32);
        var nestedType = HandBuiltModel.Class("Info");
        var nested = form is ProjectedPattern.SharedNestedGetter or ProjectedPattern.DeferredNestedGetter;
        var capturedId = new CatchAllPattern(node, f.Int32, capture);
        Pattern entry = form switch
        {
            ProjectedPattern.ConjunctionInGuardedArm => new ConjunctionPattern(node, f.Int32, [compare(6, ComparisonKind.GreaterThan), compare(8, ComparisonKind.LessThan)]),
            ProjectedPattern.SharedNestedGetter or ProjectedPattern.DeferredNestedGetter => nestedProperty("Id", capturedId),
            _ => capturedId,
        };
        var typeTest = new TypeTestPattern(node, type, null);
        Pattern later = form switch
        {
            ProjectedPattern.NegatedMember => property(new NegatedPattern(node, f.Int32, compare(8))),
            ProjectedPattern.DisjunctiveMember => property(new DisjunctionPattern(node, f.Int32, [compare(1), compare(7)])),
            ProjectedPattern.CompoundReceiver => new ConjunctionPattern(node, type,
                [typeTest, new NegatedPattern(node, type, property(compare(8))),
                    new DisjunctionPattern(node, type, [property(compare(1)), property(compare(7))])]),
            ProjectedPattern.SharedNestedGetter => property(nestedProperty("Id", compare(7))),
            ProjectedPattern.DeferredNestedGetter => property(nestedProperty("Next", compare(7))),
            _ => property(compare(7), form == ProjectedPattern.TypedProperty ? typeTest : null),
        };

        var taskDefinition = f.Model.Type("Task<>");
        var task = new ConstructedType(taskDefinition, [f.Boolean]);
        var check = new Method("CheckAsync", task, [new Parameter("id", f.Int32)], new MemberModifiers { IsStatic = true });
        var drop = new Method("Drop", f.Boolean, [], new MemberModifiers { IsIntrinsic = true }) { DeclaringType = taskDefinition };
        var value = form == ProjectedPattern.ConjunctionInGuardedArm ? (Expression)number(7) : Ref(capture);
        var access = new MemberAccessExpression(node, f.Call(check, value), "Drop", f.Boolean);
        var awaited = new InvocationExpression(node, access, [], f.Boolean, drop, []);
        var guarded = property(entry);
        var choice = new SwitchExpression(node, subject,
            [first, new SwitchArm(node, guarded, awaited, value), new SwitchArm(node, later, null, number(7)),
                new SwitchArm(node, new CatchAllPattern(node, type, null), null, number(0))], f.Int32);
        var plan = new LifetimePlan(new FlowGraphs(), new Dictionary<LocalVariable, LocalDeclarationStatement>());
        plan.Bind(new RelevantPatternLifetime(new MovingPatternSite(named, binding, subject, first, first)));

        using var active = LifetimeLowering.Enter(plan);
        var emitted = Emitted(HandBuiltModel.Block(Return(choice)));
        var memberName = nested ? "Info" : "Id";
        var projection = Assert.Single(Regex.Matches(emitted,
            @"case \{ " + memberName + @": var (?<capture>__e\d+) \}:\s*\{\s*(?<saved>__e\d+) = \k<capture>;"));
        _ = Assert.Single(Regex.Matches(emitted, @"\{ " + memberName + ":"));
        var saved = projection.Groups["saved"].Value;
        InOrder(emitted, projection.Value, "finally", ".Drop();", $"switch ({saved})", $"case {guardedCase}", $"case {laterCase}");

        LiteralExpression number(int value)
        {
            return HandBuiltModel.Literal(f.Int32, value);
        }

        ComparisonPattern compare(int value, ComparisonKind kind = ComparisonKind.Equal)
        {
            return new ComparisonPattern(node, f.Int32, kind, number(value));
        }

        PropertyPattern property(Pattern pattern, TypeTestPattern? tested = null)
        {
            return new PropertyPattern(node, type,
                [new PropertySubpattern(node, nested ? "Info" : "Id", pattern, pattern.NarrowedType, new NotFoundResult())], typeTest: tested);
        }

        PropertyPattern nestedProperty(string name, Pattern test)
        {
            return new PropertyPattern(node, nestedType,
                [new PropertySubpattern(node, name, test, f.Int32, new NotFoundResult())]);
        }
    }

    public enum ProjectedPattern
    {
        ConjunctionInGuardedArm,
        NegatedMember,
        DisjunctiveMember,
        TypedProperty,
        CompoundReceiver,
        SharedNestedGetter,
        DeferredNestedGetter,
    }

    [Theory]
    [InlineData(SharedPattern.MultipleMembers, "{ Id: 7, Flag: var ", "{ Id: 7, Flag: true }")]
    [InlineData(SharedPattern.MemberSubset, "{ Id: 7, Flag: var ", "{ Flag: true }")]
    [InlineData(SharedPattern.Conjunction, "{ Id: 7, Flag: var ", "Value and { Id: 7, Flag: true }")]
    [InlineData(SharedPattern.Negation, "{ Id: 7, Flag: var ", "not { Id: 7, Flag: false }")]
    [InlineData(SharedPattern.Disjunction, "{ Id: 7, Flag: var ", "{ Id: 7, Flag: true } or { Id: 8, Flag: false }")]
    [InlineData(SharedPattern.DisjunctiveEntry, "{ Id: 7, Flag: true } or { Id: 8, Flag: false }", "{ Id: 7, Flag: true }")]
    [InlineData(SharedPattern.SingleMemberEntry, "{ Flag: var ", "{ Id: 7, Flag: true }")]
    [InlineData(SharedPattern.GuardedSubset, "{ Id: 7, Flag: var ", "{ Id: 7, Flag: true }")]
    [InlineData(SharedPattern.DisjointGetter, "{ Id: 7, Flag: var ", "not { Id: 7 } and { Other: true }")]
    [InlineData(SharedPattern.NestedEntry, "{ Info: { Value: 7 }, Flag: var ", "{ Flag: true }")]
    [InlineData(SharedPattern.ProjectedNestedGetter, "{ Info: { Value: 7 } and var ", "({ Next: 7 }, true)")]
    [InlineData(SharedPattern.UnreadGetter, "{ Id: 7, Flag: var ", "{ Loud: true }")]
    [InlineData(SharedPattern.DiscardedGetter, "{ Id: var _, Flag: var ", "{ Id: 7, Flag: true }")]
    public void NativeMatchingDefersOnlyTestsThatReuseEarlierReads(SharedPattern form, string entryHead, string laterHead)
    {
        var node = HandBuiltModel.Node();
        var type = f.DisciplinedValue("ref-struct", SubstructuralDiscipline.Relevant);
        var subject = f.Call(new Method("Make", type, [], new MemberModifiers { IsStatic = true }));
        var resource = f.Local("resource", type);
        var namedPattern = new TypeTestPattern(node, type, resource);
        var first = new SwitchArm(node, namedPattern, f.Condition(), number(0));
        var flag = f.Local("flag", f.Boolean);
        var flagCapture = member("Flag", new CatchAllPattern(node, f.Boolean, flag));
        var idTest = member("Id", test(number(7)));
        var info = HandBuiltModel.Class("Info");
        var same = property(idTest, member("Flag", test(boolean(true))));
        var alternate = new DisjunctionPattern(node, type,
            [same, property(member("Id", test(number(8))), member("Flag", test(boolean(false))))]);
        Pattern entry = form switch
        {
            SharedPattern.SingleMemberEntry => property(flagCapture),
            SharedPattern.DisjunctiveEntry => alternate,
            SharedPattern.NestedEntry or SharedPattern.ProjectedNestedGetter => property(infoTest("Value"), flagCapture),
            SharedPattern.DiscardedGetter => property(member("Id", new CatchAllPattern(node, f.Int32, null)), flagCapture),
            _ => property(idTest, flagCapture),
        };
        var typeTest = new TypeTestPattern(node, type, null);
        var subset = property(member("Flag", test(boolean(true))));
        Pattern later = form switch
        {
            SharedPattern.MemberSubset or SharedPattern.NestedEntry => subset,
            SharedPattern.ProjectedNestedGetter => property(infoTest("Next"), member("Flag", test(boolean(true)))),
            SharedPattern.UnreadGetter => property(member("Loud", test(boolean(true)))),
            SharedPattern.Conjunction => new ConjunctionPattern(node, type, [typeTest, same]),
            SharedPattern.Negation => new NegatedPattern(node, type, property(idTest, member("Flag", test(boolean(false))))),
            SharedPattern.Disjunction => alternate,
            SharedPattern.DisjointGetter => new ConjunctionPattern(node, type,
                [new NegatedPattern(node, type, property(idTest)), property(member("Other", test(boolean(true))))]),
            _ => same,
        };
        var taskDefinition = f.Model.Type("Task<>");
        var task = new ConstructedType(taskDefinition, [f.Boolean]);
        var check = new Method("CheckAsync", task, [new Parameter("flag", f.Boolean)], new MemberModifiers { IsStatic = true });
        var drop = new Method("Drop", f.Boolean, [], new MemberModifiers { IsIntrinsic = true }) { DeclaringType = taskDefinition };
        var argument = form == SharedPattern.DisjunctiveEntry ? (Expression)boolean(true) : Ref(flag);
        var access = new MemberAccessExpression(node, f.Call(check, argument), "Drop", f.Boolean);
        var awaited = new InvocationExpression(node, access, [], f.Boolean, drop, []);
        var arms = new List<SwitchArm> { first };
        if(form == SharedPattern.SingleMemberEntry)
        {
            arms.Add(new SwitchArm(node, property(member("Id", test(number(8)))), f.Condition(), number(8)));
        }

        arms.Add(new SwitchArm(node, entry, awaited, number(1)));
        if(form == SharedPattern.GuardedSubset)
        {
            arms.Add(new SwitchArm(node, subset, f.Condition(), number(2)));
        }

        arms.Add(new SwitchArm(node, later, null, number(7)));
        arms.Add(new SwitchArm(node, new CatchAllPattern(node, type, null), null, number(0)));
        var choice = new SwitchExpression(node, subject, arms, f.Int32);
        var plan = new LifetimePlan(new FlowGraphs(), new Dictionary<LocalVariable, LocalDeclarationStatement>());
        plan.Bind(new RelevantPatternLifetime(new MovingPatternSite(namedPattern, resource, subject, first, first)));

        using var active = LifetimeLowering.Enter(plan);
        var emitted = Emitted(HandBuiltModel.Block(Return(choice)));
        if(form is SharedPattern.UnreadGetter or SharedPattern.DiscardedGetter)
        {
            InOrder(emitted, entryHead, "when ", "await Sink.CheckAsync(flag)", $"case {laterHead}:");
            Assert.DoesNotContain("switch (true)", emitted);
            return;
        }

        if(form == SharedPattern.ProjectedNestedGetter)
        {
            Assert.Matches(@"case \{ Info: \{ Value: 7 \} and var __e\d+, Flag: var flag and var __e\d+ \}:", emitted);
            InOrder(emitted, entryHead, "finally", ".Drop();", "switch ((", "when await Sink.CheckAsync(", $"case {laterHead}:");
            return;
        }

        if(form == SharedPattern.DisjunctiveEntry)
        {
            InOrder(emitted, $"case {entryHead} when ", $"case {laterHead} when ", "finally", ".Drop();", "switch (true)",
                "&& await Sink.CheckAsync(true)");
            return;
        }

        var capture = Regex.Match(emitted, Regex.Escape($"case {entryHead}") + @"(?<value>__e\d+) } when (?<record>__e\d+)\(\k<value>\):");
        Assert.True(capture.Success, emitted);
        var name = capture.Groups["value"].Value;
        var record = capture.Groups["record"].Value;
        var copy = Regex.Match(emitted, $@"bool {record}\(bool {name}\)\s*\{{\s*(?<saved>__e\d+) = {name};");
        Assert.True(copy.Success, emitted);
        var saved = copy.Groups["saved"].Value;
        InOrder(emitted, capture.Value, $"case {laterHead} when ", "finally", ".Drop();", "switch (true)",
            $"&& await Sink.CheckAsync({saved})", "case true when ");
        Assert.DoesNotContain(entryHead, emitted[emitted.IndexOf("switch (true)", StringComparison.Ordinal)..]);

        LiteralExpression number(int value)
        {
            return HandBuiltModel.Literal(f.Int32, value);
        }

        LiteralExpression boolean(bool value)
        {
            return HandBuiltModel.Literal(f.Boolean, value);
        }

        ComparisonPattern test(LiteralExpression value)
        {
            return new ComparisonPattern(node, value.Type, ComparisonKind.Equal, value);
        }

        PropertySubpattern infoTest(string name)
        {
            return member("Info", new PropertyPattern(node, info, [member(name, test(number(7)))]));
        }

        PropertySubpattern member(string name, Pattern pattern)
        {
            return new PropertySubpattern(node, name, pattern, pattern.NarrowedType, new NotFoundResult());
        }

        PropertyPattern property(params PropertySubpattern[] members)
        {
            return new PropertyPattern(node, type, members);
        }
    }

    public enum SharedPattern
    {
        MultipleMembers,
        MemberSubset,
        Conjunction,
        Negation,
        Disjunction,
        DisjunctiveEntry,
        SingleMemberEntry,
        GuardedSubset,
        DisjointGetter,
        NestedEntry,
        ProjectedNestedGetter,
        UnreadGetter,
        DiscardedGetter,
    }
}