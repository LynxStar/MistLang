using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private sealed class SwitchGuardValue(
        SwitchExpression choice, IReadOnlyList<SwitchArm> arms, Dictionary<Expression, List<SwitchGuardFragment>> fragments)
        : SwitchGuardFragment(choice)
    {
        private readonly Dictionary<SwitchArm, string> finish = new(ReferenceEqualityComparer.Instance);
        private PendingPatternReleases? pending;
        private string? end;
        private bool awaitsEnd;

        // The enclosing finally blocks unwind in reverse order, releasing any active child before this switch.
        public override IEnumerable<(string? Flag, string Release)> Cleanup =>
            pending!.Cleanup.Concat(fragments.Values.SelectMany(children => children).SelectMany(child => child.Cleanup));

        public static SwitchGuardValue? Create(SwitchExpression choice, HashSet<LocalVariable> enclosing)
        {
            var arms = PackTuplePatterns.Reached(choice).ToList();
            if(LifetimeLowering.LentAt(choice.Scrutinee) is not null || RefStructs.Is(choice.Type) || HasSwitchGuardBindings(arms))
            {
                return null;
            }

            var bound = arms.Select(LifetimeLowering.Active.BindingAt).OfType<RelevantPatternLifetime>().ToList();
            if(bound.Count == 0 || bound.Any(lifetime => RefStructs.Is(lifetime.Site.Binding.Type)))
            {
                return null;
            }

            var fragments = new Dictionary<Expression, List<SwitchGuardFragment>>(ReferenceEqualityComparer.Instance);
            if(!plan(choice.Scrutinee, enclosing))
            {
                return null;
            }

            foreach(var arm in arms)
            {
                var scoped = new HashSet<LocalVariable>(enclosing);
                scoped.UnionWith(BodyWalker.DescendantsAndSelf(arm).OfType<Pattern>().Select(pattern => pattern.Binding).OfType<LocalVariable>());
                if(!plan(arm.Guard, scoped) || !plan(arm.Result, scoped))
                {
                    return null;
                }
            }

            return new SwitchGuardValue(choice, arms, fragments);

            bool plan(Expression? expression, HashSet<LocalVariable> scoped)
            {
                if(expression is null)
                {
                    return true;
                }

                if(SwitchGuardMethod.PlanInPlace(expression, scoped) is not { } children)
                {
                    return false;
                }

                fragments[expression] = children;
                return true;
            }
        }

        public override void Declare(CSharpWriter writer, DiagnosticBag diagnostics)
        {
            foreach(var fragment in fragments.Values.SelectMany(children => children))
            {
                fragment.Declare(writer, diagnostics);
            }

            pending = PendingPatternReleases.Declare(arms, LifetimeLowering.Active, writer, nativeGuards: true, trackArmResults: true)!;
            if(arms.Any(arm => arm.Guard is not null && pending.For(arm) is not null) && arms.Any(arm => pending.For(arm) is null))
            {
                end = TemporaryName();
                awaitsEnd = arms.Select(pending.For).Any(slot => slot is not null && AwaitsHeldEnd(slot.Binding.Type));
                writer.WriteLine($"{(awaitsEnd ? $"async {TaskOf("bool")}" : "bool")} {end}()");
                using(writer.Block())
                {
                    pending.End(writer);
                    writer.WriteLine("return true;");
                }
            }

            foreach(var arm in arms)
            {
                if(pending.For(arm) is not { } slot)
                {
                    continue;
                }

                var method = TemporaryName();
                finish.Add(arm, method);
                var type = TypeNameEmitter.Emit(slot.Binding.Type);
                var resultType = TemporaryName();
                var awaits = AwaitsHeldEnd(slot.Binding.Type);
                var returns = awaits ? $"async {TaskOf(resultType)}" : resultType;
                var release = awaits ? $"int _, {type} value" : $"ref int active, ref {type} value";
                var ending = Released("value", slot.Binding.Type);
                writer.WriteLine($"{StaticUnlessOwing(ending)}{returns} {method}<{resultType}>({resultType} result, {release})");
                using(writer.Block())
                {
                    if(!awaits)
                    {
                        writer.WriteLine("active = 0;");
                    }

                    writer.WriteLine(ending);
                    writer.WriteLine("return result;");
                }
            }
        }

        public override string Call(DiagnosticBag diagnostics)
        {
            using var patterns = LocalNames.EnterPatterns();
            var writer = new CSharpWriter();
            var releases = pending!;
            writer.Append("(");
            PatternStorage? storage;
            bool live;
            using(Bind(fragments[choice.Scrutinee], diagnostics))
            {
                storage = EmitSwitchSubject(choice, SwitchPrecedence + 1, writer, diagnostics, out live);
            }

            var widened = WidenedArms.Of(choice);
            writer.Append(" switch { ");
            EmitList.Separated(arms, ", ", writer, arm =>
            {
                var slot = releases.For(arm);
                if(slot is null)
                {
                    EmitArmTest(arm, choice, storage, writer, diagnostics, live, emitGuard: arm.Guard is null ? null : lead =>
                    {
                        writer.Append(lead);
                        if(PatternBindings.IndependentFallback(choice, arm))
                        {
                            releases.EndBeforeGuard(writer);
                        }

                        emitGuard(GetPrecedence(BinaryOperatorKind.LogicalAnd));
                    });
                    writer.Append(end is null ? " => " : $" => ({(awaitsEnd ? "await " : "")}{end}() ? ");
                    emitResult();
                    if(end is not null)
                    {
                        writer.Append(" : default!)");
                    }

                    return;
                }

                var captured = TemporaryName();
                using(LocalNames.RenamePatternBinding(slot.Binding, captured))
                {
                    EmitArmTest(arm, choice, storage, writer, diagnostics, live, emitGuard: lead =>
                        releases.EmitGuard(slot, lead, captured, null, writer, emitGuard));
                }

                writer.Append(" => ");
                if(arm.Guard is null)
                {
                    writer.Append($"({releases.Acquire(slot, captured)} ? ");
                }

                var resultType = AnonymousReach.Mentions(choice.Type) ? "" : $"<{TypeNameEmitter.Emit(choice.Type)}>";
                var awaits = AwaitsHeldEnd(slot.Binding.Type);
                writer.Append($"{(awaits ? "await " : "")}{finish[arm]}{resultType}(");
                using(LocalNames.RenamePatternBinding(slot.Binding, slot.Temp))
                {
                    emitResult();
                }

                writer.Append($", {releases.ReleaseArguments(slot)})");
                if(arm.Guard is null)
                {
                    writer.Append(" : default!)");
                }

                void emitGuard(int precedence)
                {
                    SwitchGuardMethod.EmitTest(arm.Guard!, fragments[arm.Guard!], precedence, writer, diagnostics);
                }

                void emitResult()
                {
                    using var replacements = Bind(fragments[arm.Result], diagnostics);
                    EmitArmResult(arm, choice.Type, widened.Contains(arm), writer, diagnostics);
                }
            });

            if(live)
            {
                writer.Append($", _ => throw new {TypeNames.Of("System.Runtime.CompilerServices.SwitchExpressionException")}()");
            }

            writer.Append(" })");
            return writer.ToString();
        }

        private static string TaskOf(string result)
        {
            return $"{TypeNames.Of("System.Threading.Tasks.Task")}<{result}>";
        }
    }
}