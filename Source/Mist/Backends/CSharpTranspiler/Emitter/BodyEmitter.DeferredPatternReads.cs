using Mist.ProgramAnalysis;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private static class DeferredPatternReads
    {
        // Native dispatch may record a later candidate early only if its tests reuse reads already made on that path.
        public static bool CanRecord(List<SwitchArm> arms, int first, IMistType subject)
        {
            var prefix = new Dictionary<string, LiteralExpression?>();
            for(var i = 0; i < arms.Count; i++)
            {
                var arm = arms[i];
                if(i >= first && arm.Guard is { } guard && ContainsAwait(guard))
                {
                    var used = BodyWalker.DescendantsAndSelf(guard).Concat(BodyWalker.DescendantsAndSelf(arm.Result))
                        .OfType<LocalReferenceExpression>().Select(reference => reference.Local).ToHashSet();
                    var alternatives = arm.Pattern is DisjunctionPattern disjunction ? disjunction.Operands : [arm.Pattern];
                    foreach(var alternative in alternatives)
                    {
                        var matched = new Dictionary<string, LiteralExpression?>(prefix);
                        RecordMatch(alternative, "", matched, used);
                        if(arms.Skip(i + 1).Any(later => Test(later.Pattern, "", matched) == Reach.UnreadMember))
                        {
                            return false;
                        }
                    }
                }

                if(FirstMember(arm.Pattern, subject) is { } member)
                {
                    _ = prefix.TryAdd(member.MemberName, null);
                }
            }

            return true;
        }

        private static PropertySubpattern? FirstMember(Pattern pattern, IMistType subject)
        {
            if(pattern is PropertyPattern { Subpatterns: [var first, ..] } property && property.NarrowedType == subject &&
                first.Pattern is ComparisonPattern { Bound: LiteralExpression } &&
                (property.TypeTest is null || DeferredSwitchTail.IsSubjectType(property.TypeTest, subject)))
            {
                return first;
            }

            if(pattern is ConjunctionPattern conjunction)
            {
                var part = conjunction.Operands.FirstOrDefault(operand => operand is not TypeTestPattern type ||
                    !DeferredSwitchTail.IsSubjectType(type, subject, allowBinding: true));
                return part is null ? null : FirstMember(part, subject);
            }

            return null;
        }

        private static void RecordMatch(Pattern pattern, string path, Dictionary<string, LiteralExpression?> reads, HashSet<LocalVariable> used)
        {
            switch(pattern)
            {
                case PropertyPattern property:
                    foreach(var member in property.Subpatterns)
                    {
                        if(member.Pattern is CatchAllPattern catchAll && (catchAll.Binding is null || !used.Contains(catchAll.Binding)))
                        {
                            continue;
                        }

                        var next = MemberPath(path, member);
                        _ = reads.TryAdd(next, null);
                        RecordMatch(member.Pattern, next, reads, used);
                    }

                    break;

                case ConjunctionPattern conjunction:
                    foreach(var operand in conjunction.Operands)
                    {
                        RecordMatch(operand, path, reads, used);
                    }

                    break;

                case ComparisonPattern { Kind: ComparisonKind.Equal, Bound: LiteralExpression literal }:
                    reads[path] = literal;
                    break;
            }
        }

        private static Reach Test(Pattern pattern, string path, Dictionary<string, LiteralExpression?> reads)
        {
            switch(pattern)
            {
                case PropertyPattern property:
                    var tests = property.Subpatterns.Select(member => TestMember(member, path, reads));
                    var match = All(tests);
                    return path.Length != 0 && match == Reach.Certain ? Reach.Possible : match;

                case ConjunctionPattern conjunction:
                    return All(conjunction.Operands.Select(operand => Test(operand, path, reads)));

                case DisjunctionPattern disjunction:
                    var any = Reach.Impossible;
                    foreach(var operand in disjunction.Operands)
                    {
                        var result = Test(operand, path, reads);
                        if(result is Reach.Certain or Reach.UnreadMember)
                        {
                            return result;
                        }

                        if(result == Reach.Possible)
                        {
                            any = result;
                        }
                    }

                    return any;

                case NegatedPattern negated:
                    return Test(negated.Operand, path, reads) switch
                    {
                        Reach.Impossible => Reach.Certain,
                        Reach.Certain => Reach.Impossible,
                        var result => result,
                    };

                case ComparisonPattern { Kind: ComparisonKind.Equal, Bound: LiteralExpression literal }:
                    if(reads.TryGetValue(path, out var known) && known is not null && known.Type == literal.Type &&
                        known.Value is bool or int or long or char or string && literal.Value?.GetType() == known.Value.GetType())
                    {
                        return Equals(known.Value, literal.Value) ? Reach.Certain : Reach.Impossible;
                    }

                    return Reach.Possible;

                case CatchAllPattern:
                    return Reach.Certain;

                default:
                    return Reach.Possible;
            }
        }

        private static Reach TestMember(PropertySubpattern member, string path, Dictionary<string, LiteralExpression?> reads)
        {
            if(member.Pattern is CatchAllPattern { Binding: null })
            {
                return Reach.Certain;
            }

            var next = MemberPath(path, member);
            return reads.ContainsKey(next) ? Test(member.Pattern, next, reads) : Reach.UnreadMember;
        }

        private static Reach All(IEnumerable<Reach> tests)
        {
            var all = Reach.Certain;
            foreach(var test in tests)
            {
                if(test is Reach.Impossible or Reach.UnreadMember)
                {
                    return test;
                }

                if(test == Reach.Possible)
                {
                    all = test;
                }
            }

            return all;
        }

        private static string MemberPath(string path, PropertySubpattern member)
        {
            return path.Length == 0 ? member.MemberName : $"{path}.{member.MemberName}";
        }

        private enum Reach
        {
            Certain,
            Possible,
            Impossible,
            UnreadMember,
        }
    }
}