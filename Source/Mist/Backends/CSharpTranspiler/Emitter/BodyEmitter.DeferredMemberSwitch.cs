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
    private sealed class DeferredMemberSwitch(Dictionary<SwitchArm, DeferredMemberSwitch.DeferredMatch> matches)
    {
        private readonly string continuing = TemporaryName();

        public static DeferredMemberSwitch? Declare(List<SwitchArm> arms, int first, IMistType subject, LifetimePlan plan, CSharpWriter writer)
        {
            if(!DeferredPatternReads.CanRecord(arms, first, subject))
            {
                return null;
            }

            var bindings = new Dictionary<SwitchArm, LocalVariable[]>();
            foreach(var arm in arms.Skip(first))
            {
                if(plan.BindingAt(arm) is not null || !TestsReceiver(arm.Pattern, subject) ||
                    ArmBindings(arm.Guard is { } guard ? [guard, arm.Result] : [arm.Result],
                        BodyWalker.DescendantsAndSelf(arm.Pattern)) is not { } locals)
                {
                    return null;
                }

                bindings.Add(arm, locals);
            }

            var matches = bindings.ToDictionary(pair => pair.Key,
                pair => new DeferredMatch(pair.Value, pair.Key.Guard is { } guard && ContainsAwait(guard)));
            var dispatch = new DeferredMemberSwitch(matches);
            writer.WriteLine($"bool {dispatch.continuing} = false;");
            foreach(var (arm, match) in matches)
            {
                dispatch.DeclareMatch(arm, match, writer);
            }

            return dispatch;
        }

        private static bool TestsReceiver(Pattern pattern, IMistType subject)
        {
            return pattern switch
            {
                PropertyPattern { Binding: null } property => property.NarrowedType == subject &&
                    (property.TypeTest is null || DeferredSwitchTail.IsSubjectType(property.TypeTest, subject)) &&
                    property.Subpatterns.All(member => DeferredSwitchTail.TestsMemberValue(member.Pattern, allowProperties: true)),
                ConjunctionPattern conjunction => conjunction.Operands.All(operand => TestsReceiver(operand, subject)),
                DisjunctionPattern disjunction => disjunction.Operands.All(operand => TestsReceiver(operand, subject)),
                NegatedPattern negated => TestsReceiver(negated.Operand, subject),
                TypeTestPattern test => DeferredSwitchTail.IsSubjectType(test, subject),
                CatchAllPattern { Binding: null } => true,
                _ => false,
            };
        }

        private void DeclareMatch(SwitchArm arm, DeferredMatch match, CSharpWriter writer)
        {
            writer.WriteLine($"bool {match.Hit} = false;");
            DeclareArmBindings(match.Names, writer);
            var parameters = match.Parameters.Select(binding => $"{TypeNameEmitter.EmitInferable(binding.Local.Type)} {binding.Name}");
            writer.WriteLine($"bool {match.Record}({string.Join(", ", parameters)})");
            using(writer.Block())
            {
                foreach(var (target, parameter) in match.Names.Zip(match.Parameters))
                {
                    writer.WriteLine($"{target.Name} = {parameter.Name};");
                }

                writer.WriteLine($"{match.Hit} = {continuing} = true;");
                writer.WriteLine(arm.Guard is null ? "return true;" : "return false;");
            }
        }

        public bool Awaits(SwitchArm arm)
        {
            return matches.TryGetValue(arm, out var match) && match.Awaits;
        }

        public string? NativeCondition(SwitchArm arm)
        {
            return matches.ContainsKey(arm) ? $"!{continuing}" : null;
        }

        public IDisposable? EnterBindings(SwitchArm arm)
        {
            return matches.TryGetValue(arm, out var match) ? LocalNames.RenamePatternBindings(match.Names) : null;
        }

        public void EmitCapture(SwitchArm arm, SwitchExpression choice, PatternStorage? storage, bool live, string start,
            CSharpWriter writer, DiagnosticBag diagnostics)
        {
            if(!matches.TryGetValue(arm, out var match))
            {
                return;
            }

            using var names = LocalNames.RenamePatternBindings(match.Parameters);
            writer.Write("case ");
            EmitArmTest(arm, choice, storage, writer, diagnostics, live, emitGuard: lead =>
            {
                writer.Append(lead);
                if(!match.Awaits)
                {
                    writer.Append($"{continuing} && ");
                }

                // A false guard keeps native pattern dispatch going with the receiver's existing member reads.
                writer.Append($"{match.Record}({string.Join(", ", match.Parameters.Select(binding => binding.Name))})");
            }, forceGuard: true);
            writer.Append(":");
            writer.AppendLine();
            writer.Indent();
            writer.WriteLine($"goto {start};");
            writer.Dedent();
        }

        public void EmitTest(SwitchArm arm, CSharpWriter writer, Action<int> emitGuard)
        {
            writer.Append($"true when {matches[arm].Hit}");
            if(arm.Guard is not null)
            {
                writer.Append(" && ");
                emitGuard(GetPrecedence(BinaryOperatorKind.LogicalAnd));
            }
        }

        public sealed class DeferredMatch(LocalVariable[] bindings, bool awaits)
        {
            public string Hit { get; } = TemporaryName();

            public string Record { get; } = TemporaryName();

            public (LocalVariable Local, string Name)[] Names { get; } = bindings.Select(binding => (binding, TemporaryName())).ToArray();

            public (LocalVariable Local, string Name)[] Parameters { get; } = bindings.Select(binding => (binding, TemporaryName())).ToArray();

            public bool Awaits { get; } = awaits;
        }
    }
}