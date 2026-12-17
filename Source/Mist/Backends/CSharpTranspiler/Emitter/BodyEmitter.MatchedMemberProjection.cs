using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private sealed class MatchedMemberProjection(
        PropertyPattern capture, (LocalVariable Local, string Name)[] members, Dictionary<SwitchArm, Pattern> tests, IMistType type)
    {
        public string Subject => members.Length == 1 ? members[0].Name : $"({string.Join(", ", members.Select(member => member.Name))})";

        public static MatchedMemberProjection? Declare(List<SwitchArm> arms, int first, IMistType subject, LifetimePlan plan, CSharpWriter writer)
        {
            var entry = arms[first];
            if(plan.BindingAt(entry) is not null || entry.Pattern is not PropertyPattern { Binding: null } property ||
                property.NarrowedType != subject || (property.TypeTest is { } test && !DeferredSwitchTail.IsSubjectType(test, subject)))
            {
                return null;
            }

            var following = arms.Skip(first + 1).ToList();
            if(following.Any(arm => plan.BindingAt(arm) is not null || (arm.Guard is { } guard && ContainsAwait(guard))))
            {
                return null;
            }

            var used = BodyWalker.DescendantsAndSelf(entry.Guard!).Concat(BodyWalker.DescendantsAndSelf(entry.Result))
                .OfType<LocalReferenceExpression>().Select(reference => reference.Local).ToHashSet();
            var memberNames = following.SelectMany(arm => ReceiverMembers(arm.Pattern)).Select(member => member.MemberName).ToHashSet();
            var needed = property.Subpatterns.Where(member => memberNames.Contains(member.MemberName)).ToArray();
            if(needed.Length == 0 || needed.Length != memberNames.Count ||
                needed.Select(member => member.MemberName).Distinct().Count() != memberNames.Count ||
                needed.Any(member => RefStructs.Is(member.MemberType) || AnonymousReach.Mentions(member.MemberType) ||
                    member.Member is PropertyResult { Property.Modifiers.IsRef: true } ||
                    (member.Pattern is CatchAllPattern any && (any.Binding is null || !used.Contains(any.Binding)))))
            {
                return null;
            }

            var type = needed.Length == 1 ? needed[0].MemberType : new TupleType(needed.Select(member => member.MemberType).ToArray());
            var tests = new Dictionary<SwitchArm, Pattern>();
            foreach(var arm in following)
            {
                if(Project(arm.Pattern, subject, needed, type) is not { } projected)
                {
                    return null;
                }

                tests.Add(arm, projected);
            }

            // Keep the entry arm's native tests and capture only the values already read by a successful match.
            var slots = needed.Select(member => (Local: new LocalVariable(TemporaryName(), member.MemberType), Name: TemporaryName())).ToArray();
            var captures = property.Subpatterns.ToArray();
            for(var i = 0; i < needed.Length; i++)
            {
                var member = needed[i];
                var bind = new CatchAllPattern(member.Pattern.Node, member.MemberType, slots[i].Local);
                var combined = new ConjunctionPattern(member.Pattern.Node, member.MemberType, [member.Pattern, bind]);
                captures[Array.IndexOf(captures, member)] = member with { Pattern = combined };
            }

            DeclareArmBindings(slots, writer);
            return new MatchedMemberProjection(new PropertyPattern(property.Node, subject, captures, typeTest: property.TypeTest), slots, tests, type);
        }

        private static IEnumerable<PropertySubpattern> ReceiverMembers(Pattern pattern)
        {
            return pattern switch
            {
                PropertyPattern property => property.Subpatterns,
                ConjunctionPattern conjunction => conjunction.Operands.SelectMany(ReceiverMembers),
                DisjunctionPattern disjunction => disjunction.Operands.SelectMany(ReceiverMembers),
                NegatedPattern negated => ReceiverMembers(negated.Operand),
                _ => [],
            };
        }

        private static Pattern? Project(Pattern pattern, IMistType subject, PropertySubpattern[] members, IMistType type)
        {
            switch(pattern)
            {
                case CatchAllPattern { Binding: null }:
                case TypeTestPattern test when DeferredSwitchTail.IsSubjectType(test, subject):
                    return new CatchAllPattern(pattern.Node, type, null);

                case PropertyPattern { Binding: null } property when property.NarrowedType == subject &&
                    (property.TypeTest is null || DeferredSwitchTail.IsSubjectType(property.TypeTest, subject)):
                    var elements = new List<Pattern>();
                    foreach(var member in members)
                    {
                        var matching = property.Subpatterns.Where(part => part.MemberName == member.MemberName).ToArray();
                        if(matching.Length > 1)
                        {
                            return null;
                        }

                        var next = matching.SingleOrDefault();
                        if(next is not null && (next.MemberType != member.MemberType ||
                            !DeferredSwitchTail.TestsMemberValue(next.Pattern, allowProperties: true) || RepeatsNestedRead(member.Pattern, next.Pattern)))
                        {
                            return null;
                        }

                        elements.Add(next?.Pattern ?? new CatchAllPattern(pattern.Node, member.MemberType, null));
                    }

                    return type is TupleType && members.Length > 1
                        ? new TuplePattern(pattern.Node, elements, type, null, null) : elements[0];

                default:
                    return null;
            }
        }

        private static bool RepeatsNestedRead(Pattern original, Pattern later)
        {
            var names = ReceiverMembers(original).Select(member => member.MemberName).ToHashSet();
            return ReceiverMembers(later).Any(member => names.Contains(member.MemberName));
        }

        public SwitchArm Capture(SwitchArm arm)
        {
            return new SwitchArm(arm.Node, capture, null, arm.Result);
        }

        public void Copy(CSharpWriter writer)
        {
            CopyArmBindings(members, writer);
        }

        public bool EmitTest(SwitchArm arm, CSharpWriter writer, DiagnosticBag diagnostics, Action<string> emitGuard)
        {
            if(!tests.TryGetValue(arm, out var pattern))
            {
                return false;
            }

            EmitArmHead(new SwitchArm(arm.Node, pattern, arm.Guard, arm.Result), type, null, writer, diagnostics, emitGuard: emitGuard);
            return true;
        }
    }
}