using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private static List<(string? Flag, string Release)> ScopeReleases(IEnumerable<(string Temp, string Flag, IMistType Type)> held)
    {
        return [.. held.Select(value => ((string?)value.Flag, ReleasedAtScope(value.Temp, value.Type)))];
    }

    internal static void EmitRound(Expression condition, Block body, Action emit, CSharpWriter writer)
    {
        EmitWrapped(ScopeReleases(LifetimeLowering.LendToRound(condition, body, writer)), 0, emit, writer);
    }

    private static void EmitHeldValue(Expression expression, string temp, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(LifetimeLowering.ConstructionOf(temp) is not { } state)
        {
            EmitMarked(expression, writer, diagnostics);
            return;
        }

        if(ConstructionLowering.TracksStackOwner(TypeNameEmitter.Closed(expression.Type)))
        {
            LifetimeLowering.Unheld(expression, () => EmitOwnerValue("StoreOwner", expression, expression.Type, $", out {state}", writer, diagnostics, OwnerCall(expression)));
            return;
        }

        writer.Append($"{ConstructionLowering.Runtime()}.Store(");
        LifetimeLowering.Unheld(expression, () => EmitConstructionValue(expression, expression.Type, writer, diagnostics));
        writer.Append($", out {state})");
    }
}