using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// An accessor receives its index as a method receives an argument, but C# gives an indexer no second signature to carry
/// construction state in. The access therefore states an alias or a transfer on the reference itself, the way a call into
/// CLR code does, and the accessor reads it on entry.
/// </summary>
internal static partial class BodyEmitter
{
    internal static bool ReceivesIndex(object owner)
    {
        return owner is Indexer indexer && indexer.ParametersList.Exists(parameter => IndexHandoffs.Receives(EmissionFlow.Graphs, parameter));
    }

    internal static void EmitIndexReceipt(object owner, object body, CSharpWriter writer, Action<CSharpWriter> emit)
    {
        if(owner is not Indexer indexer || !ReceivesIndex(indexer))
        {
            emit(writer);
            return;
        }

        if(ConstructionLowering.ReceivesIndex(indexer))
        {
            ConstructionLowering.DeclareReceived(indexer.ParametersList, TemporaryName(), writer);
        }

        using var lifetimes = LifetimeLowering.Enter(body, indexer);
        EmitOwing(AwaitsReleases, writer, owing =>
            EmitWrapped([.. HeldParameters(indexer.ParametersList.Where(parameter => IndexHandoffs.Receives(EmissionFlow.Graphs, parameter)), body, spell: null, owing)], 0, () => emit(owing), owing));
    }

    private static void EmitIndexArgument(IndexExpression index, CSharpWriter writer, DiagnosticBag diagnostics, Action emit)
    {
        if(!ConstructionLowering.StatesIndex(index))
        {
            emit();
            return;
        }

        EmitClrArgument(index.Index, index.ParameterType ?? index.Indexer!.ParametersList[0].Type, writer, diagnostics,
            LifetimeLowering.Active.IsRepeated(index) || (ConstructionLowering.WithinQuery && ConstructionLowering.LendsQueryInput(index)));
        writer.Append(".Value");
    }

    internal static void EmitIndexEntry(IndexExpression index, IMistType? type, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        EmitIndexArgument(index, writer, diagnostics, () => EmitEntering(index.Index, type, writer, diagnostics));
    }
}