using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    /// <summary>
    /// Whether a value with no statement of its own -- an initializer, an expression body, a chained argument -- makes a
    /// value it only lends (<see cref="LentValues"/>), which it must hold until it has been evaluated and then release.
    /// </summary>
    internal static bool HoldsLent(Expression value)
    {
        return LentValues.Within(value).Count > 0;
    }

    internal static void EmitHeld(Expression value, string? lead, IMistType? slot, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        using var lifetimes = LifetimeLowering.Enter(value);
        List<(string?, string)> held = [.. LifetimeLowering.Lend(value, writer).Select(lent => ((string?)lent.Flag, Released(lent.Temp, lent.Type)))];
        EmitWrapped(held, 0, () => EmitSequenced(value, lead, writer, diagnostics, slot: slot), writer);
    }
}