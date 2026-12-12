using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Model.Members;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static class IndexerEmitter
{
    public static void Emit(
        Indexer indexer, bool emitReadonly, bool readonlyGetter, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var metadataName = IndexerMetadataName.Of(indexer.DeclaringType);
        if(metadataName != "Item")
        {
            writer.WriteLine($"[System.Runtime.CompilerServices.IndexerName(\"{metadataName}\")]");
        }

        if(IntrinsicCloneEmitter.Forwards(indexer.Modifiers, indexer.DeclaringType))
        {
            IntrinsicCloneEmitter.EmitIndexer(indexer, writer, diagnostics);
            return;
        }

        var modifiers = MemberModifierEmitter.Emit(indexer.Modifiers, emitReadonly, NativeSlotFills.Fills(indexer));
        var type = RefKeywords.For(indexer.Modifiers.IsRef, indexer.Modifiers.ReturnsReadonlyRef) + TypeNameEmitter.Emit(indexer.Type);
        var parameters = ParameterEmitter.Emit(indexer.ParametersList, diagnostics);

        if(OverloadNames.Marker(indexer) is { } marker)
        {
            parameters = $"{OverloadNames.MarkerParameter(marker)}, {parameters}";
        }

        AttributeEmitter.EmitLines(indexer.DeclaredAttributesList, writer, diagnostics);
        writer.WriteLine($"{modifiers}{type} this[{parameters}]");
        using(writer.Block())
        {
            if(indexer.Getter is { } getter)
            {
                AccessorEmitter.Emit(getter, indexer, isSetter: false, readonlyGetter, writer, diagnostics, indexer.Type);
            }

            if(indexer.Setter is { } setter)
            {
                AccessorEmitter.Emit(setter, indexer, isSetter: true, isReadonly: false, writer, diagnostics);
            }
        }
    }
}