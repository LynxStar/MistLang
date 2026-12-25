using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private static bool TryEmitEndingValue(Expression discarded, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(!LifetimeLowering.Active.EndsAtStatement(discarded))
        {
            return false;
        }

        var awaits = AwaitsEndingValue(discarded);
        var expression = EndedValues.Owed(discarded);
        using var emission = EmissionDiagnostics.Enter(diagnostics, expression.Node);
        var ended = TemporaryName();
        if(ConstructionLowering.TracksStackOwner(TypeNameEmitter.Closed(expression.Type)))
        {
            EmitOwnerValue("ReleaseOwner", expression, expression.Type, $", {ConstructionRelease(expression.Type)}", writer, diagnostics, marked: true);
            return true;
        }

        if(ConstructionLowering.Tracks(TypeNameEmitter.Closed(expression.Type)))
        {
            writer.Append($"{ConstructionLowering.Runtime()}.Release(");
            EmitConstructionValue(expression, expression.Type, writer, diagnostics);
            var state = ConstructionLowering.CarriesFieldState(expression.Type) ? TemporaryName() : "_";
            var tracked = DropInsertion.EndChain(ended, expression.Type, blocking: true, state);
            writer.Append($", {StaticUnlessOwing(tracked)}({ended}, {state}) => {{ {tracked} }})");
            return true;
        }

        LifetimeLowering.RequireRuntime();
        if(awaits)
        {
            writer.Append($"await {TypeNames.Of("MistOwnership")}.EndedAsync(");
            EmitMarked(expression, writer, diagnostics);
            writer.Append($", static async {ended} => {{ {DropInsertion.EndChain(ended, expression.Type, blocking: true, awaitsDrop: true)} }})");
            return true;
        }

        writer.Append($"{TypeNames.Of("MistOwnership")}.Ended(");
        EmitMarked(expression, writer, diagnostics);
        var release = DropInsertion.EndChain(ended, expression.Type, blocking: true, dropsResult: EndedValues.OwesResult(expression));
        writer.Append($", {StaticUnlessOwing(release)}{ended} => {{ {release} }})");
        return true;
    }
}