using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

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

        var contextualSlots = (deconstruction.Initializer as TupleLiteralExpression)?.ContextualSlots;
        var tupleType = contextualSlots is null ? deconstruction.Initializer.Type : new TupleType(contextualSlots);
        var elements = TypeNameEmitter.TupleSlots(tupleType);
        var based = deconstruction.Targets
            .Select((target, i) => deconstruction.ElementConversions[i] is null && elements is not null && i < elements.Count ? SlotPredicates.Entering(target, elements[i]) ?? EnteringBase(elements[i], target.Type) : null)
            .ToList();

        if(!deconstruction.Targets.Any(HasSuspendedStorage)
            && deconstruction.ElementConversions.All(conversion => conversion is null) && based.All(entering => entering is null))
        {
            var targets = deconstruction.Targets.Select(
                target => $"{TypeNameEmitter.EmitInferable(target.Type)} {LocalNames.Of(target)}");

            writer.Write($"({string.Join(", ", targets)}) = ");
            EmitPreparedValue(deconstruction.Initializer, initial, writer, diagnostics);
            writer.Append(";");
            writer.AppendLine();
            return;
        }

        var tuple = $"__tuple{deconstruction.Initializer.Node.Span.Start}";

        writer.Write($"{TypeNameEmitter.EmitInferable(tupleType)} {tuple} = ");
        EmitPreparedValue(deconstruction.Initializer, initial, writer, diagnostics);
        writer.Append(";");
        writer.AppendLine();

        for(var i = 0; i < deconstruction.Targets.Count; i++)
        {
            var read = $"{tuple}.Item{i + 1}";
            var value = deconstruction.ElementConversions[i] is { } conversion ? CastLowering.Implicit(conversion, read, diagnostics)
                : based[i] is var (opening, closing) ? $"{opening}{read}{closing}"
                : read;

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