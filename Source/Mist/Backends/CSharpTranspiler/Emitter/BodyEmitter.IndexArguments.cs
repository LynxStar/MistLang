using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    internal static void EmitIndexArgument(IndexExpression access, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(access.Indexer is { ParametersList: [var slot] } indexer)
        {
            if(LendingConvention.ByLocation(slot))
            {
                if(BoundPart(access.Index, writer))
                {
                    return;
                }

                var carrier = IndexerLocations.Carrier(TypeNameEmitter.EmitInferable(access.ParameterType ?? slot.Type));
                writer.Append($"new {carrier}(ref ");
                EmitLocation(access.Index, writer, diagnostics);
                writer.Append(")");
                return;
            }

            if(OverloadPinning.CastFor(access.Index, slot.Type, OverloadPinning.Overloaded(indexer)) is { } pinned)
            {
                writer.Append($"(({pinned})");
                EmitSubExpression(access.Index, PrefixPrecedence, writer, diagnostics);
                writer.Append(")");
                return;
            }
        }

        EmitExpression(access.Index, writer, diagnostics);
    }

    internal static string RenderIndexArgument(IndexExpression access, DiagnosticBag diagnostics)
    {
        var writer = new CSharpWriter();
        EmitIndexArgument(access, writer, diagnostics);
        return writer.ToString();
    }
}