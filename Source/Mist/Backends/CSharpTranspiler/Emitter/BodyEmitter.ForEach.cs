using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Statements;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private static void EmitForEach(ForEachStatement loop, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var located = AsyncStructReceiver.NeedsCell(loop.GetEnumerator) ? loop.GetEnumerator : loop.MoveNext;
        if(AsyncStructReceiver.NeedsCell(located))
        {
            AsyncLentLocations.Refuse(located!, loop.Collection.Node, "foreach cannot supply a storage cell to its implicit member call", diagnostics);
            return;
        }

        var conversion = loop.ElementConversion;
        var yielded = conversion is null ? EnumerableElement.Of(loop.Collection.Type) : null;
        var based = yielded is null ? null : SlotPredicates.Entering(loop.Variable, yielded) ?? EnteringBase(yielded, loop.Variable.Type);
        var copy = BoxedTuples.CopiesBinding(loop.Variable);
        var writable = LendingConvention.Located(loop.Variable.Type);
        var name = LocalNames.Identifier(loop.Variable);
        var element = conversion is not null ? $"__element{conversion.Node.Span.Start}" : based is not null ? TemporaryName() : name;
        if(conversion is null && based is null && (copy || writable))
        {
            element = $"ǀ{TemporaryName()}";
        }

        EvaluateAhead(loop.Captures, writer, diagnostics);
        using var apart = EvaluateApart(loop.Collection, writer, diagnostics);

        using(EmitHoisted(loop.Collection, writer, diagnostics))
        {
            var elementType = conversion?.Operand.Type ?? (based is null ? loop.Variable.Type : yielded!);
            writer.Write($"foreach ({TypeNameEmitter.EmitInferable(elementType)} {element} in ");
            EmitExpression(loop.Collection, writer, diagnostics);
            writer.Append(")");
            writer.AppendLine();
        }

        using(writer.Block())
        {
            if(conversion is not null)
            {
                writer.WriteLine($"{TypeNameEmitter.EmitInferable(loop.Variable.Type)} {name} = {CastLowering.Implicit(conversion, element, diagnostics)};");
            }
            else if(based is var (opening, closing))
            {
                writer.WriteLine($"{TypeNameEmitter.EmitInferable(loop.Variable.Type)} {name} = {opening}{element}{closing};");
            }
            else if(copy)
            {
                writer.WriteLine($"{TypeNameEmitter.EmitInferable(loop.Variable.Type)} {name} = {BoxedTuples.Copy(loop.Variable.Type, element, null, preserveDefault: true)};");
            }
            else if(writable)
            {
                writer.WriteLine($"{TypeNameEmitter.EmitInferable(loop.Variable.Type)} {name} = {element};");
            }

            CapturedReceivers.EmitBinding(loop.Variable, name, writer);
            EmitBlock(loop.Body, writer, diagnostics);
        }
    }
}