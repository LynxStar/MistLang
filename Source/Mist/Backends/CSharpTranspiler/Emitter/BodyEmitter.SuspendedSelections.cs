using System.Globalization;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    [ThreadStatic]
    private static (SwitchExpression Choice, SuspendedSelection Selection)? capturing;

    private static string PrepareSelectedLocation(
        Expression expression, CSharpWriter writer, DiagnosticBag diagnostics, SwitchExpression? selecting = null)
    {
        if(capturing is var (captured, enclosing) && ReferenceEquals(captured, selecting))
        {
            return enclosing.Capture(expression, expression.Type, writer);
        }

        using var patterns = LocalNames.EnterPatterns();
        var selection = new SuspendedSelection(diagnostics);
        var statements = writer.Fork();
        var location = selection.Capture(expression, expression.Type, statements);
        foreach(var declaration in selection.Declarations)
        {
            writer.WriteLine(declaration);
        }

        writer.Append(statements.ToString());
        return location;
    }

    private sealed class SuspendedSelection(DiagnosticBag diagnostics)
    {
        public List<string> Declarations { get; } = [];

        public string Capture(Expression expression, IMistType target, CSharpWriter writer)
        {
            var source = LocationOperand(expression);
            if(!SameLocationType(source.Type, target))
            {
                return CaptureValue(expression, target, writer);
            }

            return PlanLocation(source).KindFor(source, readOnly: false) switch
            {
                LocationKind.Switch or LocationKind.Coalesce => CaptureChoice(source, writer),
                LocationKind.Direct when StoredPayloadRoot(source) is { } payload => CapturePayload(source, payload, writer),
                LocationKind.Direct when ResumableLocationRoot(source) is { } root => CaptureRoot(source, root, writer),
                LocationKind.Temporary when NeedsHeldLocation(source) => PrepareLocation(source, writer, diagnostics),
                LocationKind.Temporary => CaptureValue(source, target, writer),
                _ => RenderBoundLocation(source, readOnly: false, diagnostics),
            };
        }

        private string CaptureChoice(Expression source, CSharpWriter writer)
        {
            // The tag survives suspension while the managed reference is formed only at the call.
            var tag = source is SwitchExpression single && !PackTuplePatterns.Reached(single.Arms).Skip(1).Any()
                ? null
                : Declare("int", " = 0");
            var locations = new List<string>();
            if(source is CoalesceExpression coalesce)
            {
                CaptureCoalesce(coalesce, writer, choose);
            }
            else
            {
                var choice = (SwitchExpression)source;
                using var subject = EmitHoistedScrutinee(choice, writer, diagnostics);
                var outer = capturing;
                capturing = (choice, this);
                try
                {
                    ConditionalLowering.EmitArms(choice, (arm, _) => choose(Capture(arm.Result, choice.Type, writer)), writer, diagnostics);
                }
                finally
                {
                    capturing = outer;
                }
            }

            return tag is null ? locations[0] : SelectedLocation(tag, locations);

            void choose(string location)
            {
                if(tag is not null)
                {
                    writer.WriteLine($"{tag} = {locations.Count.ToString(CultureInfo.InvariantCulture)};");
                }

                locations.Add(location);
            }
        }

        private void CaptureCoalesce(CoalesceExpression coalesce, CSharpWriter writer, Action<string> choose)
        {
            var reached = ReachedField(coalesce, readOnly: false);
            var operand = reached?.Receiver ?? coalesce.Left;
            var carrier = reached is not null && !HoldsValuePayload(operand)
                ? CaptureValue(operand, operand.Type, writer)
                : Capture(operand, operand.Type, writer);
            var result = Requirement.Unrefined(TypeNameEmitter.Closed(coalesce.Type));
            var unwrap = HoldsValuePayload(operand) && (reached is not null || !OptionalUnion.IsOptional(result));
            var present = unwrap ? NullablePayload(carrier) : carrier;
            if(reached is not null)
            {
                var receiver = unwrap ? $"({present})" : $"{carrier}!";
                present = $"{receiver}.{IdentifierSpelling.Of(reached.MemberName)}";
            }

            writer.WriteLine($"if ({carrier} is not null)");
            using(writer.Block())
            {
                choose(present);
            }

            writer.WriteLine("else");
            using(writer.Block())
            {
                choose(Capture(coalesce.Right, coalesce.Type, writer));
            }
        }

        private string CaptureRoot(Expression source, Expression root, CSharpWriter writer)
        {
            if(StaticLocationField(root) is not null)
            {
                var location = RenderBoundLocation(source, readOnly: false, diagnostics);
                var unsafeType = TypeNames.Of("System.Runtime.CompilerServices.Unsafe");
                writer.WriteLine($"_ = {unsafeType}.IsNullRef(in {location});");
                return location;
            }

            var type = root is IndexExpression index
                ? $"({TypeNameEmitter.EmitInferable(index.Receiver.Type)} Array, int Index)"
                : TypeNameEmitter.EmitInferable(((MemberAccessExpression)root).Receiver.Type);
            var saved = CaptureLocationRoot(root, readOnly: false, diagnostics);
            var storage = Declare(type, " = default!");
            writer.WriteLine($"{storage} = {saved.Value};");
            return saved.Restore(source, storage, readOnly: false, diagnostics);
        }

        private string CapturePayload(Expression source, ResultPropagationExpression payload, CSharpWriter writer)
        {
            var carrier = CaptureValue(payload.Operand, payload.Operand.Type, writer);
            using var captured = new UnitHoisting.Hoisting([], []);
            captured.Bind(payload.Operand, carrier);
            using var checkedResult = EmitHoisted(payload, writer, diagnostics);
            var location = ResultPayloads.Stored(carrier, ResultTypes.Of(TypeNameEmitter.Closed(payload.Result.Type))!)!;
            using var stored = new BoundCallScope(new Dictionary<Expression, string>(ReferenceEqualityComparer.Instance) { [payload] = location });
            return RenderDirectLocation(source, diagnostics, replayStable: true);
        }

        private string CaptureValue(Expression source, IMistType target, CSharpWriter writer)
        {
            var storage = Declare(TypeNameEmitter.EmitInferable(target), " = default!");
            EmitSequenced(source, $"{storage} = ", writer, diagnostics, slot: target);
            return storage;
        }

        private string Declare(string type, string initializer)
        {
            var name = TemporaryName();
            Declarations.Add($"{type} {name}{initializer};");
            return name;
        }

        private static string NullablePayload(string storage)
        {
            var nullable = TypeNames.Of("System.Nullable");
            var unsafeType = TypeNames.Of("System.Runtime.CompilerServices.Unsafe");
            return $"{unsafeType}.AsRef(in {nullable}.GetValueRefOrDefaultRef(in {storage}))";
        }
    }
}