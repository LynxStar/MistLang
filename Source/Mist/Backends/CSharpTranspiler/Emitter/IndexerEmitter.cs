using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static class IndexerEmitter
{
    public static void Emit(
        Indexer indexer, bool emitReadonly, bool readonlyGetter, CSharpWriter writer, DiagnosticBag diagnostics, StructType? absorbing = null,
        (string Interface, Indexer Slot)? answering = null)
    {
        foreach(var parameter in indexer.ParametersList)
        {
            if(LendingConvention.AllowsPrivateCopy(parameter)
                && LendingConvention.LocatedStruct(TypeNameEmitter.Closed(parameter.Type))
                && (parameter.DeclarationNode ?? indexer.DeclarationNode) is { } at)
            {
                if(absorbing is null)
                {
                    AsyncLentLocations.Refuse("this[]", at,
                        "the indexer cannot take a borrowed struct by location. Use a named method with a borrowed parameter", diagnostics);
                }

                return;
            }
        }

        if(indexer.ParametersList.Find(parameter => parameter.Modifier is { IsRef: true, IsReadonly: false }) is { } aliased
            && (aliased.DeclarationNode ?? indexer.DeclarationNode) is { } declared)
        {
            if(absorbing is null && indexer.DeclaringType is not ConcreteType { CloneSource: not null })
            {
                AsyncLentLocations.Refuse("this[]", declared,
                    "no index expression can write 'ref' and no C# indexer can take a 'ref' parameter. Use a named method with a 'ref' parameter", diagnostics);
            }

            return;
        }

        var fillsNativeSlot = NativeSlotFills.Fills(indexer);
        var asyncGetter = AsyncPromotion.IsPromoted(indexer.Getter);
        var asyncSetter = AsyncPromotion.IsPromoted(indexer.Setter);
        if(asyncGetter || asyncSetter)
        {
            if(AsyncAccessorEmitter.Refused(indexer, indexer.DeclaringType, indexer.Modifiers, indexer.DeclarationNode, fillsNativeSlot, diagnostics))
            {
                return;
            }

            var offset = indexer.DeclarationNode?.Span.Start ?? 0;
            AsyncAccessorEmitter.Emit(indexer.Getter, indexer, "Item", offset, indexer.Type, false, indexer.Modifiers, indexer.ParametersList, writer, diagnostics);
            AsyncAccessorEmitter.Emit(indexer.Setter, indexer, "Item", offset, indexer.Type, true, indexer.Modifiers, indexer.ParametersList, writer, diagnostics);
            if((asyncGetter || indexer.Getter is null) && (asyncSetter || indexer.Setter is null))
            {
                return;
            }
        }

        var metadataName = IndexerMetadataName.Of(absorbing ?? indexer.DeclaringType);
        if(metadataName != "Item" && answering is null)
        {
            writer.WriteLine($"[{TypeNames.Attribute("System.Runtime.CompilerServices.IndexerName")}(\"{metadataName}\")]");
        }

        if(IntrinsicCloneEmitter.Forwards(indexer.Modifiers, indexer.DeclaringType))
        {
            IntrinsicCloneEmitter.EmitIndexer(indexer, writer, diagnostics);
            return;
        }

        var access = AccessorAccess.Of(indexer);
        var memberReadonly = emitReadonly || (asyncSetter && readonlyGetter);
        var modifiers = answering is null ? MemberModifierEmitter.Emit(indexer.Modifiers, memberReadonly, fillsNativeSlot, access.Member) : "";
        var type = RefKeywords.For(indexer.Modifiers.IsRef, indexer.Modifiers.ReturnsReadonlyRef) + TypeNameEmitter.Emit(indexer.Type);
        var parameters = ParameterEmitter.Emit(indexer.ParametersList, diagnostics, isIndexer: true);

        if(OverloadNames.Marker(indexer) is { } marker)
        {
            parameters = $"{OverloadNames.MarkerParameter(marker)}, {parameters}";
        }

        AttributeEmitter.EmitLines(indexer.DeclaredAttributesList, writer, diagnostics);
        writer.WriteLine($"{modifiers}{type} {(answering is { } named ? $"{named.Interface}." : "")}this[{parameters}]");
        using(writer.Block())
        {
            if(indexer.Getter is { } getter && !asyncGetter && answering is not { Slot.Getter: null })
            {
                AccessorEmitter.Emit(getter, indexer, isSetter: false, readonlyGetter && !asyncSetter, writer, diagnostics, indexer.Type, access.Getter, memberReadonly: memberReadonly);
            }

            if(indexer.Setter is { } setter && !asyncSetter && answering is not { Slot.Setter: null })
            {
                AccessorEmitter.Emit(setter, indexer, isSetter: true, isReadonly: false, writer, diagnostics, access: access.Setter, memberReadonly: memberReadonly);
            }
        }
    }
}