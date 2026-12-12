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
        if(replace is { IsTake: true, Value: DefaultExpression fill } && DefaultSynthesis.StorageZero(fill.Type) is { } zero)
        {
            value.Append(zero);
        }
        else
        {
            EmitEntering(replace.Value, replace.Slot.Type, value, diagnostics);
        }

        var slotType = AnonymousReach.Mentions(replace.Slot.Type) ? null : TypeNameEmitter.Emit(replace.Slot.Type);
        writer.Append(ExchangeLowering.Replace(slot, value.ToString(), slotType));
    }

    private static string RenderLocation(Expression location, DiagnosticBag diagnostics)
    {
        if(location is LocalReferenceExpression local)
        {
            return OptionalLoan(local) ?? LocalNames.Of(local.Local);
        }

        using var element = LocatingElement(location);
        return Render(location, diagnostics);
    }
}