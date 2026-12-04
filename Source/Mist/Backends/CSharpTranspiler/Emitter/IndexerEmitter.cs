using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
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
        var type = TypeNameEmitter.Emit(indexer.Type);
        var locations = indexer.ParametersList.Where(LendingConvention.ByLocation)
            .ToDictionary(parameter => parameter, _ => BodyEmitter.TemporaryName());
        var parameters = ParameterEmitter.Emit(indexer.ParametersList, diagnostics, parameter => locations.GetValueOrDefault(parameter)
            ?? IdentifierSpelling.Of(parameter.Name), indexer: true);
        var prologue = locations.Select(location => $"ref var {IdentifierSpelling.Of(location.Key.Name)} = ref {location.Value}.Value;").ToList();
        var names = indexer.ParametersList.Select(parameter => parameter.Name).Concat(locations.Values).ToList();

        AttributeEmitter.EmitLines(indexer.DeclaredAttributesList, writer, diagnostics);
        writer.WriteLine($"{modifiers}{type} this[{parameters}]");
        using(writer.Block())
        {
            if(indexer.Getter is { } getter)
            {
                AccessorEmitter.Emit(getter, isSetter: false, readonlyGetter, writer, diagnostics, indexer.Type, prologue, names);
            }

            if(indexer.Setter is { } setter)
            {
                AccessorEmitter.Emit(setter, isSetter: true, isReadonly: false, writer, diagnostics, prologue: prologue, parameterNames: names);
            }
        }
    }
}