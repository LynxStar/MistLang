using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private static Dictionary<SwitchArm, SwitchObservations.Decision>? ObserveSequentialArms(
        SwitchExpression choice, IReadOnlyList<SwitchArm> arms, CSharpWriter writer)
    {
        var observations = new SwitchObservations();
        var plan = LifetimeLowering.Active;
        var decisions = new Dictionary<SwitchArm, SwitchObservations.Decision>(ReferenceEqualityComparer.Instance);
        foreach(var arm in arms)
        {
            if(observations.Plan(arm, choice.Scrutinee.Type, RequiredArmBindings(arm, plan).Materialized) is not { } decision)
            {
                return null;
            }

            decisions.Add(arm, decision);
        }

        if(!observations.HasReads)
        {
            return null;
        }

        observations.Declare(writer);
        return decisions;
    }

    private sealed partial class SwitchObservationsFlow
    {
        private readonly SwitchObservations observations;
        private readonly List<Arm> arms;

        private SwitchObservationsFlow(SwitchObservations observations, List<Arm> arms)
        {
            this.observations = observations;
            this.arms = arms;
        }

        public static SwitchObservationsFlow? Plan(SwitchExpression choice, List<SwitchArm> arms, LifetimePlan plan)
        {
            if(blockingAwaits || !RefStructs.Is(choice.Scrutinee.Type))
            {
                return null;
            }

            var awaitingGuards = arms.Where(arm => arm.Guard is { } guard && ContainsAwait(guard))
                .ToHashSet<SwitchArm>(ReferenceEqualityComparer.Instance);
            var firstAwait = arms.FindIndex(awaitingGuards.Contains);
            if(firstAwait < 0 ||
                arms.Skip(firstAwait).Any(arm => plan.BindingAt(arm) is not null))
            {
                return null;
            }

            var observations = new SwitchObservations(allowStackStorage: true);
            var decisions = new List<Arm>();
            var hasScrutineeCleanup = arms.Any(arm => plan.BindingAt(arm) is RelevantPatternLifetime);
            foreach(var arm in arms)
            {
                var bindings = RequiredArmBindings(arm, plan);
                if(LocationBindings(arm.Pattern, choice.Scrutinee, arm, held: false).Any() ||
                    observations.Plan(arm, choice.Scrutinee.Type, bindings.Materialized) is not { } test)
                {
                    return null;
                }

                ResumeTarget? resume = null;
                if(awaitingGuards.Contains(arm))
                {
                    var guard = arm.Guard!;
                    if(CarryArmBindings(bindings.Referenced) is { } carried)
                    {
                        resume = new ResumeTarget(TemporaryName(), carried.Select(binding => (binding, TemporaryName())).ToArray(), BeforeGuard: true);
                    }
                    else if(!hasScrutineeCleanup && AwaitsOnlyOnGuardExit(arm, guard, plan))
                    {
                        resume = new ResumeTarget(TemporaryName(), [], BeforeGuard: false);
                    }
                    else
                    {
                        return null;
                    }
                }

                if(resume is null && hasScrutineeCleanup && ContainsAwait(arm.Result) && DeferredArmResults.ResultBindings(arm) is null)
                {
                    return null;
                }

                decisions.Add(new Arm(arm, test, resume));
            }

            return (observations.HasReads || !hasScrutineeCleanup) && CanResume(decisions) ? new SwitchObservationsFlow(observations, decisions) : null;
        }

        private static bool AwaitsOnlyOnGuardExit(SwitchArm arm, Expression guard, LifetimePlan plan)
        {
            var exits = AsyncCallGraph.OwnNodes(guard)
                .Where(node => node is IsPatternExpression or SwitchArm && plan.AwaitsPatternExit(node)).ToList();
            return exits.Count > 0 && !ContainsAwait(guard, null, includePatternExits: false) &&
                exits.All(test => plan.Bound(arm).Any(lifetime => ReferenceEquals(lifetime.Site.Test, test)));
        }

        public void Emit(SwitchExpression choice, Action<SwitchArm> result, CSharpWriter writer, DiagnosticBag diagnostics)
        {
            var plan = LifetimeLowering.Active;
            var deferred = arms.Any(arm => plan.BindingAt(arm.Source) is RelevantPatternLifetime)
                ? DeferredArmResults.Declare(arms.Where(arm => arm.Resume is null).Select(arm => arm.Source), plan, writer)
                : null;
            observations.Declare(writer);
            foreach(var arm in arms)
            {
                if(arm.Resume is { } target)
                {
                    DeclareArmBindings(target.Bindings, writer);
                }
            }

            var done = TemporaryName();
            using(writer.Block())
            {
                var pending = PendingPatternReleases.Declare(arms.Select(arm => arm.Source).ToList(), plan,
                    writer, trackArmResults: true);
                EmitWrapped(pending?.Cleanup.ToList() ?? [], 0, () =>
                {
                    var subject = EmitSwitchStorage(choice, null, writer, diagnostics);
                    EmitTests(0, subject, pending, deferred, done, result, writer, diagnostics);
                }, writer);
            }

            for(var i = 0; i < arms.Count; i++)
            {
                var arm = arms[i];
                if(arm.Resume is not { } target)
                {
                    continue;
                }

                writer.WriteLine($"{target.Label}:");
                using(writer.Block())
                {
                    if(target.BeforeGuard)
                    {
                        using var bindings = LocalNames.RenamePatternBindings(target.Bindings);
                        EmitMatched(arm.Source, null, null, done, result, writer, diagnostics);
                    }

                    EmitTests(i + 1, null, null, null, done, result, writer, diagnostics);
                }
            }

            deferred?.Emit(result, writer);
            writer.WriteLine($"{done}:;");
        }

        private void EmitTests(int first, string? subject, PendingPatternReleases? pending, DeferredArmResults? deferred, string done,
            Action<SwitchArm> result, CSharpWriter writer, DiagnosticBag diagnostics)
        {
            for(var i = first; i < arms.Count; i++)
            {
                var arm = arms[i];
                var test = SwitchObservations.Render(arm.Decision, subject, diagnostics);
                if(test != "true")
                {
                    writer.WriteLine($"if ({test})");
                }

                using(writer.Block())
                {
                    if(subject is not null && arm.Resume is { } target)
                    {
                        if(target.BeforeGuard)
                        {
                            CopyArmBindings(target.Bindings, writer);
                        }
                        else
                        {
                            EmitMatched(arm.Source, pending, null, done, result, writer, diagnostics);
                        }

                        writer.WriteLine($"goto {target.Label};");
                    }
                    else
                    {
                        if(!PatternBindings.TestsSwitchResult(arm.Source) && arms.Skip(i + 1).All(later => !PatternBindings.TestsSwitchResult(later.Source)))
                        {
                            pending?.End(writer);
                        }

                        EmitMatched(arm.Source, pending, deferred, done, result, writer, diagnostics);
                    }
                }

                if(test == "true" && (arm.Source.Guard is null || (subject is not null && arm.Resume is not null)))
                {
                    return;
                }
            }

            writer.WriteLine($"throw new {TypeNames.Of("System.Runtime.CompilerServices.SwitchExpressionException")}();");
        }

        private static void EmitMatched(SwitchArm arm, PendingPatternReleases? pending, DeferredArmResults? deferred, string done, Action<SwitchArm> result,
            CSharpWriter writer, DiagnosticBag diagnostics)
        {
            var slot = pending?.For(arm);
            if(slot is not null)
            {
                pending!.Defer(arm, writer);
                if(LifetimeLowering.LentAt(LifetimeLowering.Active.BindingAt(arm)!.Site.Scrutinee) is { } stored)
                {
                    writer.WriteLine($"{stored.Flag} = false;");
                }
            }

            using var binding = slot is null ? null : LocalNames.RenamePatternBinding(slot.Binding, slot.Temp);
            EmitSwitchGuardScopes(arm,
                (group, next) => GuardChain.EmitNested([group], BinaryOperatorKind.LogicalAnd, writer, diagnostics, next),
                _ => select(), writer, diagnostics);

            void select()
            {
                if(slot is null)
                {
                    pending?.End(writer);
                }

                if(deferred?.Jump(arm, writer) != true)
                {
                    result(arm);
                    writer.WriteLine($"goto {done};");
                }
            }
        }

        private sealed record Arm(SwitchArm Source, SwitchObservations.Decision Decision, ResumeTarget? Resume);

        private sealed record ResumeTarget(string Label, (LocalVariable Local, string Name)[] Bindings, bool BeforeGuard);
    }
}