using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private sealed record ProjectedMember(PropertySubpattern Member, Dictionary<SwitchArm, Pattern> Tests);

    // The continuation can suspend once the original dispatch has released its stack-only storage.
    private sealed class DeferredSwitchTail(List<SwitchArm> arms, int boundary, SwitchArm? entry, (LocalVariable Local, string Name)[] names,
        ProjectedMember? projection = null, DeferredMemberSwitch? sharedMembers = null, int? resume = null,
        MatchedMemberProjection? matchedMembers = null)
    {
        public string Start { get; } = TemporaryName();

        public string End { get; } = TemporaryName();

        public string? Selection { get; } = matchedMembers?.Subject ?? (entry is null ? null : TemporaryName());

        public bool ContinuesOnMiss => matchedMembers is null;

        public IReadOnlyList<SwitchArm> SubjectArms { get; } = arms.GetRange(0, boundary);

        public IReadOnlyList<SwitchArm> ContinuingArms { get; } = arms[(resume ?? (entry is null ? boundary : boundary - 1))..];

        public static DeferredSwitchTail? Declare(List<SwitchArm> arms, IMistType subject, LifetimePlan plan, CSharpWriter writer)
        {
            if(blockingAwaits || !arms.Any(arm => arm.Guard is not null &&
                plan.BindingAt(arm) is RelevantPatternLifetime lifetime && RefStructs.Is(lifetime.Site.Binding.Type)))
            {
                return null;
            }

            var boundary = arms.FindLastIndex(arm => !AlwaysMatches(arm.Pattern, subject)) + 1;
            var firstAwaitingGuard = arms.FindIndex(arm => arm.Guard is { } test && ContainsAwait(test));
            if(firstAwaitingGuard < 0)
            {
                return null;
            }

            if(firstAwaitingGuard < boundary - 1 && RefStructs.Is(subject))
            {
                if(TryProject(arms, firstAwaitingGuard, boundary, subject, plan, writer) is { } projected)
                {
                    return projected;
                }

                if(DeferredMemberSwitch.Declare(arms, firstAwaitingGuard, subject, plan, writer) is { } members)
                {
                    return new DeferredSwitchTail(arms, arms.Count, null, [], sharedMembers: members, resume: firstAwaitingGuard);
                }

                var awaiting = arms[firstAwaitingGuard];
                if(ArmBindings([awaiting.Guard!, awaiting.Result], BodyWalker.DescendantsAndSelf(awaiting.Pattern)) is { } bindings &&
                    MatchedMemberProjection.Declare(arms, firstAwaitingGuard, subject, plan, writer) is { } matched)
                {
                    var locals = bindings.Select(binding => (Local: binding, Name: TemporaryName())).ToArray();
                    DeclareArmBindings(locals, writer);
                    return new DeferredSwitchTail(arms, arms.Count, awaiting, locals, resume: firstAwaitingGuard, matchedMembers: matched);
                }
            }

            var last = arms[boundary - 1];
            if(last.Guard is { } guard && ContainsAwait(guard) && plan.BindingAt(last) is null &&
                DeclareArmBindings([guard, last.Result], BodyWalker.DescendantsAndSelf(last.Pattern), writer) is { } names)
            {
                var tail = new DeferredSwitchTail(arms, boundary, last, names);
                writer.WriteLine($"bool {tail.Selection} = false;");
                return tail;
            }

            var first = arms.FindIndex(boundary, arm => arm.Guard is { } test && ContainsAwait(test));
            return first < 0 ? null : new DeferredSwitchTail(arms, first, null, []);
        }

        private static DeferredSwitchTail? TryProject(List<SwitchArm> arms, int first, int boundary, IMistType subject,
            LifetimePlan plan, CSharpWriter writer)
        {
            PropertySubpattern? member = null;
            var tests = new Dictionary<SwitchArm, Pattern>();
            for(var i = first; i < boundary; i++)
            {
                var arm = arms[i];
                if(plan.BindingAt(arm) is not null)
                {
                    return null;
                }

                if(i != first && AlwaysMatches(arm.Pattern, subject))
                {
                    continue;
                }

                if(ProjectPattern(arm.Pattern, subject, ref member) is not { } test)
                {
                    return null;
                }

                tests.Add(arm, test);
            }

            if(member is null || RefStructs.Is(member.MemberType) || AnonymousReach.Mentions(member.MemberType))
            {
                return null;
            }

            var tail = new DeferredSwitchTail(arms, first + 1, arms[first], [], new ProjectedMember(member, tests));
            writer.WriteLine($"{TypeNameEmitter.EmitInferable(member.MemberType)} {tail.Selection} = default!;");
            return tail;
        }

        private static Pattern? ProjectPattern(Pattern pattern, IMistType subject, ref PropertySubpattern? member)
        {
            switch(pattern)
            {
                case PropertyPattern { Binding: null, Subpatterns: [var next] } property when property.NarrowedType == subject &&
                    (property.TypeTest is null || IsSubjectType(property.TypeTest, subject)):
                    member ??= next;
                    return next.MemberName == member.MemberName && next.MemberType == member.MemberType && TestsMemberValue(next.Pattern, allowProperties: true)
                        ? next.Pattern : null;

                case NegatedPattern negated:
                    return ProjectPattern(negated.Operand, subject, ref member) is { } operand
                        ? new NegatedPattern(pattern.Node, operand.NarrowedType, operand) : null;

                case ConjunctionPattern or DisjunctionPattern:
                    var conjunctive = pattern is ConjunctionPattern;
                    var operands = pattern is ConjunctionPattern conjunction ? conjunction.Operands : ((DisjunctionPattern)pattern).Operands;
                    var tests = new List<Pattern>();
                    foreach(var part in operands)
                    {
                        if(conjunctive && part is TypeTestPattern type && IsSubjectType(type, subject))
                        {
                            continue;
                        }

                        if(ProjectPattern(part, subject, ref member) is not { } test)
                        {
                            return null;
                        }

                        tests.Add(test);
                    }

                    return tests.Count switch
                    {
                        0 => null,
                        1 => tests[0],
                        _ when conjunctive => new ConjunctionPattern(pattern.Node, member!.MemberType, tests),
                        _ => new DisjunctionPattern(pattern.Node, member!.MemberType, tests),
                    };

                default:
                    return null;
            }
        }

        public static bool IsSubjectType(TypeTestPattern test, IMistType subject, bool allowBinding = false)
        {
            return test is
            {
                Refinement: null, Constituent: null, TestsAbsence: false, MovesScrutinee: false,
                Captures.Count: 0, TupleSlotConstituents.Count: 0
            } && (test.Binding is null || allowBinding) && test.NarrowedType == subject && !Compared(subject, subject);
        }

        private static bool AlwaysMatches(Pattern pattern, IMistType subject)
        {
            return pattern is CatchAllPattern { Binding: null } ||
                (pattern is TypeTestPattern typeTest && RefStructs.Is(subject) && IsSubjectType(typeTest, subject));
        }

        public static bool TestsMemberValue(Pattern pattern, bool allowProperties = false)
        {
            return pattern switch
            {
                ComparisonPattern { Bound: LiteralExpression } or CatchAllPattern { Binding: null or { IsRef: false } } => true,
                ConjunctionPattern conjunction => conjunction.Operands.All(operand => TestsMemberValue(operand, allowProperties)),
                DisjunctionPattern disjunction => disjunction.Operands.All(operand => TestsMemberValue(operand, allowProperties)),
                NegatedPattern negated => TestsMemberValue(negated.Operand, allowProperties),
                PropertyPattern { Binding: null, TypeTest: null } property when allowProperties =>
                    property.Subpatterns.All(member => TestsMemberValue(member.Pattern, allowProperties)),
                _ => false,
            };
        }

        public IDisposable? EnterBindings(SwitchArm arm)
        {
            return sharedMembers?.EnterBindings(arm) ??
                (projection is null && ReferenceEquals(arm, entry) ? LocalNames.RenamePatternBindings(names) : null);
        }

        public bool ReplacesNativeArm(SwitchArm arm)
        {
            return ReferenceEquals(arm, entry) || sharedMembers?.Awaits(arm) == true;
        }

        public string? NativeCondition(SwitchArm arm)
        {
            return sharedMembers?.NativeCondition(arm);
        }

        public bool EmitSubjectArm(SwitchArm arm, SwitchExpression choice, PatternStorage? storage, bool live, CSharpWriter writer,
            DiagnosticBag diagnostics)
        {
            if(sharedMembers is not null)
            {
                sharedMembers.EmitCapture(arm, choice, storage, live, Start, writer, diagnostics);
                return sharedMembers.Awaits(arm);
            }

            if(!ReferenceEquals(arm, entry))
            {
                return false;
            }

            var patternArm = matchedMembers?.Capture(arm) ?? arm;
            LocalVariable? captured = null;
            if(projection?.Member is { } member)
            {
                captured = new LocalVariable(TemporaryName(), member.MemberType);
                var capture = new CatchAllPattern(member.Pattern.Node, member.MemberType, captured);
                var pattern = new PropertyPattern(arm.Pattern.Node, choice.Scrutinee.Type, [member with { Pattern = capture }]);
                patternArm = new SwitchArm(arm.Node, pattern, null, arm.Result);
            }

            writer.Write("case ");
            EmitArmTest(patternArm, choice, storage, writer, diagnostics, live, includeGuard: false);
            writer.Append(":");
            writer.AppendLine();
            using(writer.Block())
            {
                CopyArmBindings(names, writer);
                if(matchedMembers is not null)
                {
                    matchedMembers.Copy(writer);
                }
                else
                {
                    var selection = captured is null ? "true" : LocalNames.Of(captured);
                    writer.WriteLine($"{Selection} = {selection};");
                }

                writer.WriteLine($"goto {Start};");
            }

            return true;
        }

        public void EmitContinuationHead(SwitchArm arm, CSharpWriter writer, DiagnosticBag diagnostics, Action<int> emitGuard)
        {
            if(sharedMembers is not null)
            {
                sharedMembers.EmitTest(arm, writer, emitGuard);
                return;
            }

            if(projection?.Tests.TryGetValue(arm, out var pattern) == true)
            {
                var test = new SwitchArm(arm.Node, pattern, arm.Guard, arm.Result);
                EmitArmHead(test, projection.Member.MemberType, null, writer, diagnostics, emitGuard: appendGuard);
                return;
            }

            if(matchedMembers?.EmitTest(arm, writer, diagnostics, appendGuard) == true)
            {
                return;
            }

            writer.Append(matchedMembers is null && ReferenceEquals(arm, entry) ? "true" : "var _");
            if(arm.Guard is not null)
            {
                appendGuard(" when ");
            }

            void appendGuard(string lead)
            {
                writer.Append(lead);
                emitGuard(GetPrecedence(BinaryOperatorKind.LogicalAnd));
            }
        }
    }

    private static (LocalVariable Local, string Name)[]? DeclareArmBindings(
        IEnumerable<Expression> uses, IEnumerable<object> patterns, CSharpWriter writer)
    {
        if(ArmBindings(uses, patterns) is not { } bindings)
        {
            return null;
        }

        var names = bindings.Select(binding => (Local: binding, Name: TemporaryName())).ToArray();
        DeclareArmBindings(names, writer);
        return names;
    }

    private static void DeclareArmBindings(IEnumerable<(LocalVariable Local, string Name)> names, CSharpWriter writer)
    {
        foreach(var (local, name) in names)
        {
            writer.WriteLine($"{TypeNameEmitter.EmitInferable(local.Type)} {name} = default!;");
        }
    }

    private static void CopyArmBindings(IEnumerable<(LocalVariable Local, string Name)> names, CSharpWriter writer)
    {
        foreach(var (local, name) in names)
        {
            writer.WriteLine($"{name} = {LocalNames.Of(local)};");
        }
    }
}