using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private static void EmitSwap(SwapExpression swap, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        writer.Append(ExchangeLowering.Swap(RenderLocation(swap.Left, diagnostics), RenderLocation(swap.Right, diagnostics)));
    }

    private static void EmitReplace(ReplaceExpression replace, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var slot = RenderLocation(replace.Slot, diagnostics);
        var value = new CSharpWriter();
        EmitEntering(replace.Value, replace.Slot.Type, value, diagnostics);
        writer.Append(ExchangeLowering.Replace(slot, value.ToString()));
    }

    private static string RenderLocation(Expression location, DiagnosticBag diagnostics)
    {
        return location is LocalReferenceExpression local ? LocalNames.Of(local.Local) : Render(location, diagnostics);
    }
}