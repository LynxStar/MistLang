using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Statements;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    /// <summary>
    /// Each target spelled with its own type rather than through <c>var</c>, so both Mist forms lower to
    /// one shape and the types are the ones the MODEL resolved -- a <c>var</c> form would hand the choice
    /// back to C#'s inference, which types a target by the element as C# sees it and not as Mist does.
    /// </summary>
    private static void EmitDeconstruction(
        TupleDeconstructionStatement deconstruction, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        EvaluateAhead(deconstruction.Captures, writer, diagnostics);
        using var hoisted = PreparePatternValue(deconstruction, deconstruction.Initializer, writer, diagnostics, out var initial);

        var elements = TypeNameEmitter.Closed(deconstruction.Initializer.Type) is ITupleType initialized ? TypeNameEmitter.Expand(initialized.ElementTypes) : null;
        var based = deconstruction.Targets
            .Select((target, i) => deconstruction.ElementConversions[i] is null && elements is not null && i < elements.Count ? EnteringBase(elements[i], target.Type) : null)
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

        writer.Write($"{TypeNameEmitter.EmitInferable(deconstruction.Initializer.Type)} {tuple} = ");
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