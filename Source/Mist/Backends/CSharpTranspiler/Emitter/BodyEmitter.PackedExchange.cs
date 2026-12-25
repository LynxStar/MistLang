using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private static string? PackedSwap(SwapExpression swap, DiagnosticBag diagnostics)
    {
        if(PackedPath(swap.Left) is null && PackedPath(swap.Right) is null)
        {
            return null;
        }

        var left = ExchangeSlot(swap.Left, diagnostics);
        var right = ExchangeSlot(swap.Right, diagnostics);
        return $"{PackedEmitter.Runtime}.Swap<{left.Type}, {right.Type}, {TypeNameEmitter.Emit(swap.Left.Type)}>(ref {left.Location}, {left.Path}, ref {right.Location}, {right.Path})";
    }

    private static string? PackedReplacement(ReplaceExpression replace, DiagnosticBag diagnostics)
    {
        if(PackedPath(replace.Slot) is null)
        {
            return null;
        }

        var slot = ExchangeSlot(replace.Slot, diagnostics);
        return $"{PackedEmitter.Runtime}.Replace<{slot.Type}, {TypeNameEmitter.Emit(replace.Slot.Type)}>({ReplacementValue(replace, diagnostics)}, ref {slot.Location}, {slot.Path})";
    }

    private static (string Type, string Location, string Path) ExchangeSlot(Expression slot, DiagnosticBag diagnostics)
    {
        return PackedPath(slot) is { } packed
            ? (PackedOwner(packed), PackedReceiver(packed, diagnostics), PackedNames(packed))
            : (TypeNameEmitter.Emit(slot.Type), RenderLocation(slot, diagnostics), "null");
    }
}