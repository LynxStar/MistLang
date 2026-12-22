using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private sealed class PendingPatternReleases(string selector, Dictionary<SwitchArm, PendingPatternReleases.Slot> slots)
    {
        public bool HasGuardRelease => slots.Values.Any(slot => slot.Finish is not null);

        public IEnumerable<(string? Flag, string Release)> Cleanup => slots.Values.Select(slot => (
            (string?)$"{selector} == {slot.Id}", $"{selector} = 0; {Released(slot.Temp, slot.Binding.Type)}"));

        public static PendingPatternReleases? Declare(
            IReadOnlyList<SwitchArm> arms, LifetimePlan plan, CSharpWriter writer, bool nativeGuards = false, bool trackArmResults = false)
        {
            var lastTest = arms.LastOrDefault(PatternBindings.TestsSwitchResult);
            var comparesLater = lastTest is not null;
            var tracked = new List<(SwitchArm Arm, bool Defers)>();
            var hasGuardedFallback = false;
            foreach(var arm in arms)
            {
                if(ReferenceEquals(arm, lastTest))
                {
                    comparesLater = false;
                }

                hasGuardedFallback |= !comparesLater && !PatternBindings.TestsSwitchResult(arm) && arm.Guard is not null;
                if(plan.BindingAt(arm) is RelevantPatternLifetime &&
                    (trackArmResults || (arm.Guard is not null && (nativeGuards || comparesLater))))
                {
                    tracked.Add((arm, comparesLater));
                }
            }

            if(tracked.Count == 0)
            {
                return null;
            }

            var selector = TemporaryName();
            writer.WriteLine($"var {selector} = 0;");
            var slots = new Dictionary<SwitchArm, Slot>(ReferenceEqualityComparer.Instance);
            foreach(var (arm, defers) in tracked)
            {
                var binding = plan.BindingAt(arm)!.Site.Binding;
                var temp = TemporaryName();
                var type = TypeNameEmitter.EmitInferable(binding.Type);
                writer.WriteLine($"{type} {temp} = default!;");
                var finish = nativeGuards && ((arm.Guard is not null && !defers) || hasGuardedFallback) ? DeclareRejection(type, binding, writer) : null;
                slots.Add(arm, new Slot(slots.Count + 1, temp, binding, finish, defers));
            }

            return new PendingPatternReleases(selector, slots);
        }

        private static Rejection DeclareRejection(string type, LocalVariable binding, CSharpWriter writer)
        {
            var name = TemporaryName();
            var awaits = !blockingAwaits && TaskResult.Awaits(binding.Type);
            var signature = awaits ? $"async {TypeNames.Of("System.Threading.Tasks.Task")}<bool> {name}({type} value)"
                : $"bool {name}(ref int active, ref {type} value)";
            var release = Released("value", binding.Type);
            writer.WriteLine($"{StaticUnlessOwing(release)}{signature}");
            using(writer.Block())
            {
                if(!awaits)
                {
                    writer.WriteLine("active = 0;");
                }

                writer.WriteLine(release);
                writer.WriteLine("return false;");
            }

            return new Rejection(name, awaits);
        }

        public Slot? For(SwitchArm arm)
        {
            return slots.GetValueOrDefault(arm);
        }

        public void EmitGuard(Slot slot, string lead, string captured, string? source, CSharpWriter writer, Action<int> emitTest)
        {
            writer.Append($"{lead}{Acquire(slot, captured)} && ");
            if(source is not null)
            {
                writer.Append($"!({source} = false) && ");
            }

            using var names = LocalNames.RenamePatternBinding(slot.Binding, slot.Temp);
            if(slot.Defers || slot.Finish is not { } finish)
            {
                emitTest(GetPrecedence(BinaryOperatorKind.LogicalAnd));
                return;
            }

            // The constant false keeps variables introduced by the user's guard definitely assigned in the arm.
            writer.Append("(");
            emitTest(GetPrecedence(BinaryOperatorKind.LogicalOr));
            writer.Append($" || ({ReleaseTest(slot, finish)} && false))");
        }

        public void EndBeforeGuard(CSharpWriter writer)
        {
            foreach(var slot in slots.Values)
            {
                if(slot.Finish is { } finish)
                {
                    writer.Append($"({selector} != {slot.Id} || !({ReleaseTest(slot, finish)})) && ");
                }
            }
        }

        private string ReleaseTest(Slot slot, Rejection finish)
        {
            return finish.Awaits ? $"({selector} = 0) == 0 && await {finish.Name}({slot.Temp})"
                : $"{finish.Name}(ref {selector}, ref {slot.Temp})";
        }

        public string Acquire(Slot slot, string captured)
        {
            return $"({slot.Temp} = {captured}) is var _ && ({selector} = {slot.Id}) == {slot.Id}";
        }

        public string ReleaseArguments(Slot slot)
        {
            return !blockingAwaits && TaskResult.Awaits(slot.Binding.Type)
                ? $"{selector} = 0, {slot.Temp}" : $"ref {selector}, ref {slot.Temp}";
        }

        public void Supersede(CSharpWriter writer)
        {
            writer.WriteLine($"{selector} = 0;");
        }

        public void Defer(SwitchArm arm, CSharpWriter writer)
        {
            if(slots.TryGetValue(arm, out var slot))
            {
                writer.WriteLine($"{slot.Temp} = {LocalNames.Of(slot.Binding)};");
                writer.WriteLine($"{selector} = {slot.Id};");
            }
        }

        public void End(CSharpWriter writer)
        {
            foreach(var (condition, release) in Cleanup)
            {
                EmitGuarded(condition, release, writer);
            }
        }

        public sealed record Rejection(string Name, bool Awaits);

        public sealed record Slot(int Id, string Temp, LocalVariable Binding, Rejection? Finish, bool Defers);
    }
}