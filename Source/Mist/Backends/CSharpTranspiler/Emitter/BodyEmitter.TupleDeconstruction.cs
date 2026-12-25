using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Statements;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    /// <summary>
    /// Each target is spelled with the type the model resolved rather than <c>var</c>, which would let C# type it by the
    /// element as C# sees it.
    /// </summary>
    private static void EmitDeconstruction(
        TupleDeconstructionStatement deconstruction, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        EvaluateAhead(deconstruction.Captures, writer, diagnostics);
        using var apart = EvaluateApart(deconstruction.Initializer, writer, diagnostics);
        using var hoisted = PreparePatternValue(deconstruction, deconstruction.Initializer, writer, diagnostics, out var initial);

        var tupleType = EvaluatedType(deconstruction.Initializer);
        var elements = TypeNameEmitter.TupleSlots(tupleType);
        var tuple = $"__tuple{deconstruction.Initializer.Node.Span.Start}";
        var entered = deconstruction.Targets
            .Select((target, i) => deconstruction.ElementConversions[i] is null && elements is not null && i < elements.Count ? EnteringRead(target, elements[i], target.Type, $"{tuple}.Item{i + 1}") : null)
            .ToList();

        if(!deconstruction.Targets.Any(HasSuspendedStorage)
            && deconstruction.ElementConversions.All(conversion => conversion is null) && entered.All(entering => entering is null))
        {
            var targets = deconstruction.Targets.Select(
                target => $"{TypeNameEmitter.EmitInferable(target.Type)} {LocalNames.Of(target)}");

            writer.Write($"({string.Join(", ", targets)}) = ");
            if(initial is null && ReadsTupleAtRunTime(deconstruction.Initializer, tupleType))
            {
                EmitEntering(deconstruction.Initializer, tupleType, writer, diagnostics);
            }
            else
            {
                writer.Append(initial is null && !TypeParameterOccurrences.BearsUnknown(tupleType) && DynamicOperands.Is(deconstruction.Initializer)
                    ? $"({TypeNameEmitter.Emit(tupleType)})" : "");
                EmitPreparedValue(deconstruction.Initializer, initial, writer, diagnostics);
            }

            writer.Append(";");
            writer.AppendLine();
            return;
        }

        writer.Write($"{TypeNameEmitter.EmitInferable(tupleType)} {tuple} = ");
        EmitPreparedValue(deconstruction.Initializer, initial, writer, diagnostics);
        writer.Append(";");
        writer.AppendLine();

        for(var i = 0; i < deconstruction.Targets.Count; i++)
        {
            var read = $"{tuple}.Item{i + 1}";
            var value = deconstruction.ElementConversions[i] is { } conversion ? ConvertedRead(conversion, read, diagnostics)
                : entered[i] ?? read;

            var target = deconstruction.Targets[i];
            var name = LocalNames.Of(target);
            if(SuspendedStorageType(target) is { } storage)
            {
                writer.WriteLine($"var {name} = new {storage}({value});");
            }
            else
            {
                writer.WriteLine($"{TypeNameEmitter.EmitInferable(target.Type)} {name} = {value};");
            }
        }
    }
}