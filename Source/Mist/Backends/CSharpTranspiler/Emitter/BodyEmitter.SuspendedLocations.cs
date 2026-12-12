using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    internal static bool NeedsLocationPreparation(Expression argument)
    {
        var source = LocationOperand(argument);
        return PlanLocation(source).KindFor(source, readOnly: false) switch
        {
            LocationKind.Temporary => NeedsHeldLocation(source),
            LocationKind.Direct => source is LocalReferenceExpression { IsNarrowed: true } || LenderStorage.Of(source) is null,
            _ => true,
        };
    }

    private static string PrepareLocation(UnitHoisting.Step step, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var source = LocationOperand(step.Expression);
        using var patterns = LocalNames.EnterPatterns();
        var effects = new CSharpWriter();
        var location = new SuspendedLocation(writer, effects, diagnostics, step.LaterWrites ?? []).Capture(source);
        using var lines = new StringReader(effects.ToString());
        while(lines.ReadLine() is { } line)
        {
            writer.WriteLine(line);
        }

        return location;
    }

    private sealed class SuspendedLocation(CSharpWriter declarations, CSharpWriter effects, DiagnosticBag diagnostics, IEnumerable<Place> laterWrites)
    {
        public string Capture(Expression expression)
        {
            var source = LocationOperand(expression);
            if(LifetimeLowering.LentAt(source) is { } held)
            {
                EmitSequenced(source, "_ = ", effects, diagnostics);
                return held.Temp;
            }

            return PlanLocation(source).KindFor(source, readOnly: false) switch
            {
                LocationKind.Coalesce => Coalesce((CoalesceExpression)source),
                LocationKind.Switch => Select((SwitchExpression)source),
                LocationKind.Assignment => Path(((AssignmentExpression)source).Target, source),
                LocationKind.CompoundAssignment => Path(((CompoundAssignmentExpression)source).Target, source),
                LocationKind.Direct => Path(source),
                _ => Save(source),
            };
        }

        private string Path(Expression target, Expression? update = null)
        {
            using var parts = new UnitHoisting.Hoisting([], []);
            var storage = LenderStorage.Of(target);
            if(storage?.Element is { } element)
            {
                parts.Bind(element.Receiver, Save(element.Receiver), isLocation: true);
                parts.Bind(element.Index, Save(element.Index), isLocation: true);
            }
            else if(storage?.Receiver is { } receiver)
            {
                parts.Bind(receiver, Save(receiver), isLocation: true);
            }
            else if(storage is null)
            {
                return Save(update ?? target);
            }

            if(update is not null)
            {
                EmitSequenced(update, "_ = ", effects, diagnostics);
            }

            var location = new CSharpWriter();
            EmitLocation(target, location, diagnostics);
            return location.ToString();
        }

        private (string Selected, string Location) CaptureCarrier(Expression operand, bool receiver)
        {
            if(receiver && !HoldsValuePayload(operand))
            {
                var saved = Save(operand);
                return (saved, saved);
            }

            var source = LocationOperand(operand);
            var location = Capture(source);
            if(!HoldsValuePayload(source) || !LendingConvention.AllowsCopy(source.Type)
                || PlanLocation(source).KindFor(source, readOnly: false) == LocationKind.Temporary)
            {
                return (location, location);
            }

            // A later write can replace the selected payload. An alias can also empty the slot during suspension.
            var selected = Declare(TypeNameEmitter.EmitInferable(source.Type));
            effects.WriteLine($"{selected} = {location};");
            if(LenderStorage.Of(source) is { } storage
                && laterWrites.Any(write => write == storage.Place || (!storage.RequiresSelection && write.IsAncestorOf(storage.Place))))
            {
                return (selected, selected);
            }

            return (selected, $"({location} is null ? ref {selected} : ref {location})");
        }

        private string Coalesce(CoalesceExpression coalesce)
        {
            var field = ReachedField(coalesce, readOnly: false);
            var operand = field?.Receiver ?? coalesce.Left;
            var (selected, left) = CaptureCarrier(operand, field is not null);
            var present = Declare("bool");
            effects.WriteLine($"{present} = {selected} is not null;");
            var right = LocationOperand(coalesce.Right);
            string fallback;
            if(RepeatableLocation(right) && PlanLocation(right).KindFor(right, readOnly: false) == LocationKind.Direct)
            {
                fallback = Capture(right);
            }
            else
            {
                effects.WriteLine($"if (!{present})");
                using(effects.Block())
                {
                    fallback = Capture(right);
                }
            }

            LifetimeLowering.RequireRuntime();
            var payload = StoredLocations.Of(left, operand.Type, coalesce.Type) ?? left;
            if(field is not null)
            {
                var receiver = HoldsValuePayload(operand) ? $"global::MistOwnership.PresentPayload(ref {left})[0]" : left;
                payload = $"{receiver}.{IdentifierSpelling.Of(field.MemberName)}";
            }

            return $"({present} ? ref {payload} : ref {fallback})";
        }

        private string Select(SwitchExpression choice)
        {
            var tag = Declare("int");
            var locations = new List<string>();
            using var hoisted = EmitHoisted(choice.Scrutinee, effects, diagnostics);
            ConditionalLowering.EmitArms(choice, arm =>
            {
                effects.WriteLine($"{tag} = {locations.Count};");
                locations.Add(BindingsOutliveSelection(choice, arm) ? Capture(arm.Result) : Save(arm.Result));
            }, effects, diagnostics);

            return SelectedLocation(tag, locations);
        }

        private string Save(Expression expression)
        {
            var name = Declare(TypeNameEmitter.EmitInferable(expression.Type));
            EmitSequenced(expression, $"{name} = ", effects, diagnostics);
            return name;
        }

        private string Declare(string type)
        {
            var name = TemporaryName();
            declarations.WriteLine($"{type} {name} = default!;");
            return name;
        }
    }
}