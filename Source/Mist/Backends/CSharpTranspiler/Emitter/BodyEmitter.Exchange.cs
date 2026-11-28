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
        var replaced = ExchangeLowering.Replace(slot, value.ToString(), slotType);

        if(LifetimeLowering.Active.Overwrite(replace) is null)
        {
            writer.Append(replaced);
            return;
        }

        _ = LifetimeLowering.Replacing(null);
        var old = TemporaryName();
        writer.Append($"MistOwnership.Ended({replaced}, static {old} => {{ {DropInsertion.EndChain(old, replace.Type, blocking: true)} }})");
    }

    private static string RenderLocation(Expression location, DiagnosticBag diagnostics)
    {
        return location is LocalReferenceExpression local ? LocalNames.Of(local.Local) : Render(location, diagnostics);
    }
}