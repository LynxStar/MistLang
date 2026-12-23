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
    internal static bool SwitchNeedsHandoff(SwitchExpression choice)
    {
        return SwitchHoldsScrutinee(choice) || LifetimeLowering.Active.LentLeaves(choice).Count > 0;
    }

    private static bool SwitchHoldsScrutinee(SwitchExpression choice)
    {
        var plan = LifetimeLowering.Active;
        return plan.HoldsScrutinee(choice) || plan.HeldLeaves(choice).Count > 0 || plan.SwitchFieldOwner(choice) is not null
            || choice.Arms.SelectMany(plan.Bound).Any(lifetime => lifetime is PatternHandoff);
    }

    private static void HoldSelectedLeaves(SwitchExpression choice, List<(string? Flag, string Release)> held, CSharpWriter writer)
    {
        foreach(var leaf in LifetimeLowering.Active.HeldLeaves(choice))
        {
            HoldScrutinee(leaf, held, writer);
        }
    }

    /// <summary>
    /// The failed guard of a binding arm ends the leaves held for the switch when no later arm can test them.
    /// </summary>
    private static void EndSelectedLeaves(SwitchExpression choice, SwitchArm arm, List<(string? Flag, string Release)> held, CSharpWriter writer)
    {
        var plan = LifetimeLowering.Active;
        if(SwitchPreparesScrutinee(choice) && plan.BindingAt(arm) is null && PatternBindings.BindsScrutinee(arm)
            && !PatternBindings.TestsSwitchResultAfter(choice, arm))
        {
            CompleteArmReleases([.. held, .. LentLeafReleases(choice)], writer);
        }
    }

    private static List<(string? Flag, string Release)> LentLeafReleases(SwitchExpression choice)
    {
        var releases = new List<(string? Flag, string Release)>();
        foreach(var leaf in LifetimeLowering.Active.LentLeaves(choice))
        {
            if(LifetimeLowering.LentAt(leaf) is var (temp, flag))
            {
                releases.Add((flag, Released(temp, leaf.Type)));
            }
        }

        return releases;
    }

    private static void CompleteArmReleases(List<(string? Flag, string Release)> held, CSharpWriter writer)
    {
        for(var index = held.Count - 1; index >= 0; index--)
        {
            var (flag, release) = held[index];
            EmitGuarded(flag, flag is null ? release : $"{flag} = false; {release}", writer);
        }
    }

    private static void EmitEndingUnyieldedLeaves(SwitchExpression choice, SwitchArm arm, Action<Action> emit, CSharpWriter writer)
    {
        var ending = PatternBindings.YieldsOwnedBinding(arm) ? [] : LentLeafReleases(choice);
        EmitWrapped([.. ending.Select(leaf => (leaf.Flag, $"{leaf.Flag} = false; {leaf.Release}"))], 0,
            () => emit(() => CompleteArmReleases(ending, writer)), writer);
    }

    internal static void EmitSwitchArms(SwitchExpression choice, Action<SwitchArm> emitResult, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        using var patterns = LocalNames.EnterPatterns();
        var plan = LifetimeLowering.Active;
        var arms = PackTuplePatterns.Reached(choice.Arms).ToList();
        if(ReportsPatternSuspension(choice, arms.SelectMany(plan.Bound).OfType<RelevantPatternLifetime>(), diagnostics))
        {
            return;
        }

        if(!SwitchNeedsHandoff(choice) && SwitchObservationsFlow.Plan(choice, arms, plan) is { } observations)
        {
            observations.Emit(choice, emitResult, writer, diagnostics);
            return;
        }

        if(SwitchNeedsHandoff(choice) || HasSwitchGuardBindings(arms) || !SwitchGuardMethod.TryPlan(arms, out var guards))
        {
            EmitSequentialArms(choice, (arm, _) => emitResult(arm), writer, diagnostics);
            return;
        }

        if(DeferredSwitchTail.Declare(arms, choice.Scrutinee.Type, plan, writer) is { } tail)
        {
            var reads = SharedReads.Plan(choice, CopiesScrutinee(choice, native: false));
            using var sharing = reads?.Enter();
            reads?.Declare(choice.Scrutinee is LocalReferenceExpression ? Render(choice.Scrutinee, diagnostics) : null, writer);
            using(writer.Block())
            {
                EmitNativeArms(choice, tail.SubjectArms, guards, emitResult, writer, diagnostics, tail);
                writer.WriteLine($"goto {tail.End};");
            }

            writer.WriteLine($"{tail.Start}:;");
            using(writer.Block())
            {
                EmitNativeArms(choice, tail.ContinuingArms, guards, emitResult, writer, diagnostics, tail, continuation: true);
            }

            writer.WriteLine($"{tail.End}:;");
            return;
        }

        SwitchArm? scopedGuard = null;
        if(!blockingAwaits && arms.Any(arm => arm.Guard is { } guard && ContainsAwait(guard)))
        {
            var bindings = arms.Select(plan.BindingAt).OfType<RelevantPatternLifetime>().ToList();
            if(bindings is [{ Site: { Test: SwitchArm arm, Binding: var binding } }] && RefStructs.Is(binding.Type)
                && !PatternBindings.TestsSwitchResultAfter(choice, arm)
                && SwitchGuardMethod.WithRejectionCleanup(arm, binding) is { } method)
            {
                scopedGuard = arm;
                guards[arm] = [method];
            }
        }

        EmitNativeArms(choice, arms, guards, emitResult, writer, diagnostics, scopedGuard: scopedGuard);
    }

    private static bool HasSwitchGuardBindings(IEnumerable<SwitchArm> arms)
    {
        return arms.SelectMany(LifetimeLowering.Active.Bound).Any(lifetime => lifetime is RelevantPatternLifetime { Site.Test: IsPatternExpression });
    }

    private static void EmitNativeArms(SwitchExpression choice, IReadOnlyList<SwitchArm> arms,
        Dictionary<SwitchArm, List<SwitchGuardFragment>> guards, Action<SwitchArm> emitResult, CSharpWriter writer,
        DiagnosticBag diagnostics, DeferredSwitchTail? tail = null, bool continuation = false, SwitchArm? scopedGuard = null)
    {
        var executingArms = arms.Where(arm => continuation || tail?.ReplacesNativeArm(arm) != true);
        var methods = executingArms.SelectMany(arm => guards.TryGetValue(arm, out var fragments) ? fragments : []).ToList();
        foreach(var method in methods)
        {
            method.Declare(writer, diagnostics);
        }

        var plan = LifetimeLowering.Active;
        var pending = scopedGuard is null ? PendingPatternReleases.Declare(arms, plan, writer, nativeGuards: true) : null;
        var holdsStackBinding = pending is not null && executingArms.Any(arm => pending.For(arm) is { } slot && RefStructs.Is(slot.Binding.Type));
        var deferred = holdsStackBinding ? DeferredArmResults.Declare(executingArms, plan, writer) : null;
        var held = pending?.Cleanup.ToList() ?? [];
        held.AddRange(methods.SelectMany(method => method.Cleanup));
        EmitWrapped(held, 0, () =>
        {
            writer.Write("switch (");
            PatternStorage? storage = null;
            var live = false;
            if(continuation)
            {
                writer.Append(tail!.Selection ?? "true");
            }
            else
            {
                storage = EmitSwitchSubject(choice, 0, writer, diagnostics, out live);
            }

            writer.Append(")");
            writer.AppendLine();

            using(writer.Block())
            {
                foreach(var arm in arms)
                {
                    if(continuation || tail?.EmitSubjectArm(arm, choice, storage, live, writer, diagnostics) != true)
                    {
                        EmitSwitchCase(arm, choice, storage, live, pending, deferred, guards.GetValueOrDefault(arm), emitResult, writer,
                            diagnostics, continuation ? tail : null, ReferenceEquals(scopedGuard, arm), continuation ? null : tail?.NativeCondition(arm));
                    }
                }

                writer.WriteLine("default:");
                writer.Indent();
                writer.WriteLine(tail is { ContinuesOnMiss: true } && !continuation ? $"goto {tail.Start};"
                    : $"throw new {TypeNames.Of("System.Runtime.CompilerServices.SwitchExpressionException")}();");
                writer.Dedent();
            }
        }, writer);
        deferred?.Emit(emitResult, writer);
    }

    private static void EmitSwitchCase(
        SwitchArm arm, SwitchExpression choice, PatternStorage? storage, bool live, PendingPatternReleases? pending,
        DeferredArmResults? deferred,
        List<SwitchGuardFragment>? guardMethods, Action<SwitchArm> emitResult, CSharpWriter writer, DiagnosticBag diagnostics,
        DeferredSwitchTail? tail, bool scopedGuard, string? nativeCondition)
    {
        using var names = tail?.EnterBindings(arm);
        writer.Write("case ");
        var slot = pending?.For(arm);
        if(tail is not null)
        {
            tail.EmitContinuationHead(arm, writer, diagnostics, emitGuard);
        }
        else if(slot is null)
        {
            var releaseBeforeGuard = arm.Guard is not null && pending?.HasGuardRelease == true && PatternBindings.IndependentFallback(choice, arm);
            EmitArmTest(arm, choice, storage, writer, diagnostics, live,
                emitGuard: guardMethods is null && nativeCondition is null && !releaseBeforeGuard ? null : lead =>
            {
                writer.Append(lead);
                if(nativeCondition is not null)
                {
                    writer.Append(arm.Guard is null ? nativeCondition : $"{nativeCondition} && ");
                }

                if(scopedGuard && LifetimeLowering.LentAt(choice.Scrutinee) is { } stored)
                {
                    writer.Append($"!({stored.Flag} = false) && ");
                }

                if(releaseBeforeGuard)
                {
                    pending!.EndBeforeGuard(writer);
                }

                if(arm.Guard is not null)
                {
                    emitGuard(GetPrecedence(BinaryOperatorKind.LogicalAnd));
                }
            }, forceGuard: nativeCondition is not null);
        }
        else
        {
            var captured = TemporaryName();
            using var capturedName = LocalNames.RenamePatternBinding(slot.Binding, captured);
            EmitArmTest(arm, choice, storage, writer, diagnostics, live,
                emitGuard: lead => pending!.EmitGuard(slot, lead, captured, LifetimeLowering.LentAt(choice.Scrutinee)?.Flag, writer, emitGuard));
        }

        writer.Append(":");
        writer.AppendLine();
        using(writer.Block())
        {
            if(slot is not null)
            {
                using var slotName = LocalNames.RenamePatternBinding(slot.Binding, slot.Temp);
                emitResult(arm);
            }
            else if(LifetimeLowering.Active.BindingAt(arm) is RelevantPatternLifetime relevant)
            {
                pending?.Supersede(writer);
                if(LifetimeLowering.LentAt(choice.Scrutinee) is { } stored)
                {
                    writer.WriteLine($"{stored.Flag} = false;");
                }

                var binding = relevant.Site.Binding;
                EmitWrapped([(null, Released(LocalNames.Of(binding), binding.Type))], 0, () => emitResult(arm), writer);
            }
            else
            {
                pending?.End(writer);
                if(deferred?.Jump(arm, writer) == true)
                {
                    return;
                }

                emitResult(arm);
            }

            writer.WriteLine("break;");
        }

        void emitGuard(int precedence)
        {
            SwitchGuardMethod.EmitTest(arm.Guard!, guardMethods, precedence, writer, diagnostics);
        }
    }

    // Jump after dispatch so an unrelated arm can await without extending the stack-only cleanup scope.
    private sealed class DeferredArmResults(Dictionary<SwitchArm, DeferredArmResults.Target> targets)
    {
        public static DeferredArmResults? Declare(IEnumerable<SwitchArm> arms, LifetimePlan plan, CSharpWriter writer)
        {
            if(blockingAwaits)
            {
                return null;
            }

            var targets = new Dictionary<SwitchArm, Target>(ReferenceEqualityComparer.Instance);
            foreach(var arm in arms.Where(arm => plan.BindingAt(arm) is null && ContainsAwait(arm.Result)))
            {
                if(ResultBindings(arm) is not { } bindings)
                {
                    continue;
                }

                var names = bindings.Select(binding => (Local: binding, Name: TemporaryName())).ToArray();
                DeclareArmBindings(names, writer);
                targets.Add(arm, new Target(TemporaryName(), names));
            }

            return targets.Count == 0 ? null : new DeferredArmResults(targets);
        }

        public static LocalVariable[]? ResultBindings(SwitchArm arm)
        {
            var patterns = BodyWalker.DescendantsAndSelf(arm.Pattern)
                .Concat(arm.Guard is { } guard ? BodyWalker.DescendantsAndSelf(guard) : []);
            return ArmBindings([arm.Result], patterns);
        }

        public bool Jump(SwitchArm arm, CSharpWriter writer)
        {
            if(!targets.TryGetValue(arm, out var target))
            {
                return false;
            }

            CopyArmBindings(target.Names, writer);
            writer.WriteLine($"goto {target.Label};");
            return true;
        }

        public void Emit(Action<SwitchArm> emitResult, CSharpWriter writer)
        {
            var end = TemporaryName();
            writer.WriteLine($"goto {end};");
            foreach(var (arm, target) in targets)
            {
                writer.WriteLine($"{target.Label}:");
                using(writer.Block())
                {
                    using var names = LocalNames.RenamePatternBindings(target.Names);
                    emitResult(arm);
                    writer.WriteLine($"goto {end};");
                }
            }

            writer.WriteLine($"{end}:;");
        }

        public sealed record Target(string Label, (LocalVariable Local, string Name)[] Names);
    }
}