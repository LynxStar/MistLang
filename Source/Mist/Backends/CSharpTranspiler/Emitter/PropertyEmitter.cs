using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static class PropertyEmitter
{
    public static void Emit(
        Property property, bool emitReadonly, bool readonlyGetter, CSharpWriter writer, DiagnosticBag diagnostics,
        bool hides = false, bool deferInitializer = false, StructType? self = null)
    {
        if(BackingStorage.DeclaredField(property) is null && PackedEmitter.EmitMember(property, property.Modifiers, property.Type, writer))
        {
            return;
        }

        if(IntrinsicCloneEmitter.Forwards(property.Modifiers, property.DeclaringType))
        {
            IntrinsicCloneEmitter.EmitProperty(property, writer);
            return;
        }

        var fillsNativeSlot = NativeSlotFills.Fills(property);
        var asyncGetter = AsyncPromotion.IsPromoted(property.Getter);
        var asyncSetter = AsyncPromotion.IsPromoted(property.Setter);
        if((asyncGetter || asyncSetter) && AsyncAccessorEmitter.Refused(property, property.DeclaringType, property.Modifiers, property.DeclarationNode, fillsNativeSlot, diagnostics))
        {
            return;
        }

        using var constructionScope = property.Modifiers.IsStatic ? ConstructorWitnesses.NativeScope() : null;
        var access = AccessorAccess.Of(property, self: self);
        var memberReadonly = emitReadonly || (asyncSetter && readonlyGetter);
        var closing = property.ImplementedClosing;
        var modifiers = MemberModifierEmitter.Emit(property.Modifiers, memberReadonly, fillsNativeSlot, access.Member);
        var typeName = TypeNameEmitter.Emit(property.Type);
        var name = IdentifierSpelling.Of(BackingStorage.MemberName(property));
        var reference = RefKeywords.For(property.Modifiers.IsRef, property.Modifiers.ReturnsReadonlyRef);
        var declaration = $"{modifiers}{(hides ? "new " : "")}{reference}{typeName} {name}";
        var storage = BackingStorage.DeclaredField(property);
        var tracked = ConstructionLowering.TracksPropertyStorage(property);
        var init = ReadonlySetters.EmitsInit(property, self);
        var separateStorage = tracked && !ConstructionLowering.TracksStructProperty(property);
        var trackedInstanceInitializer = separateStorage && !property.Modifiers.IsStatic && !deferInitializer
            && property.Initializer is { } initial && !DefaultWitnesses.Deferred(initial, property.DeclaringType);
        if(separateStorage && !trackedInstanceInitializer)
        {
            TrackedPropertyEmitter.EmitState(property, property.Modifiers.IsStatic, writer);
        }

        var hosted = storage is null ? null : EmitDeclaredField(property, storage, typeName, writer, diagnostics, deferInitializer, self);

        if(asyncGetter || asyncSetter)
        {
            var offset = property.DeclarationNode?.Span.Start ?? 0;
            AsyncAccessorEmitter.Emit(property.Getter, property, property.Name, offset, property.Type, false, property.Modifiers, [], writer, diagnostics, self);
            AsyncAccessorEmitter.Emit(property.Setter, property, property.Name, offset, property.Type, true, property.Modifiers, [], writer, diagnostics, self);
            if((asyncGetter || property.Getter is null) && (asyncSetter || property.Setter is null))
            {
                StatementHost.EmitMethods(hosted is null ? [] : [hosted], writer, diagnostics);
                return;
            }
        }

        AttributeEmitter.EmitLines(property.DeclaredAttributesList, writer, diagnostics);

        if(!tracked && !TrackedPropertyEmitter.Replaces(property) && storage is null && AccessorEmitter.IsBodiless(property.Getter) && AccessorEmitter.IsBodiless(property.Setter))
        {
            writer.Write($"{declaration} {{ {InlineAccessors(property, access, init)} }}");
        }
        else
        {
            writer.WriteLine(declaration);
            writer.WriteLine("{");
            writer.Indent();
            EmitAccessors(property, readonlyGetter && !asyncSetter, storage, writer, diagnostics, self, memberReadonly, tracked, access, init);
            writer.Dedent();

            // Written by hand rather than through CSharpWriter.Block, whose closing brace ends its
            // line, because an initializer has to follow that brace on the same line.
            writer.Write("}");
        }

        if(!deferInitializer && storage is null && StaticDefaults.Initializer(property) is { } initializer && (property.Modifiers.IsStatic || !DefaultWitnesses.Deferred(initializer, property.DeclaringType)))
        {
            writer.Append(" = ");
            hosted = EmitInitializer(property, initializer, separateStorage, writer, diagnostics);
            writer.Append(";");
        }
        else if(!deferInitializer && storage is null && property is { Initializer: null, HasBackingStorage: true, Modifiers.IsStatic: true } && StructStamp.ForStaticStorage(property.Type, diagnostics) is { } stamp)
        {
            writer.Append($" = {stamp};");
        }

        writer.AppendLine();
        StatementHost.EmitMethods(hosted is null ? [] : [hosted], writer, diagnostics);

        if(trackedInstanceInitializer)
        {
            TrackedPropertyEmitter.EmitState(property, isStatic: false, writer, $" = {ConstructionLowering.Runtime()}.TakeInitializerState()");
        }

        if(tracked)
        {
            TrackedPropertyEmitter.EmitStore(property, name, property.Modifiers.IsStatic, init, writer);
        }

        if((self ?? property.DeclaringType) is ConcreteType holding)
        {
            ConfinedDefaultRelays.EmitQualified(holding, property, writer);
        }

        if(closing is not null && !ClosingProperties.IsKeyed(ClosingProperties.Slot(property)) && !SlotBridgeEmitter.Implements(property)
            && (self is null || AbsorbedAbstracts.Implements(self, TypeNameEmitter.Closed(closing), property)))
        {
            var forwarded = (property.Getter is null ? "" : $"get => this.{name}; ") + (property.Setter is null ? "" : $"{(property.Setter.IsInit ? "init" : "set")} => this.{name} = value; ");
            writer.WriteLine($"{TupleNameBridgeEmitter.QualifiedType(property, closing) ?? typeName} {MethodEmitter.ClosingName(closing, property.DeclaringType)}.{IdentifierSpelling.Of(property.Name)} {{ {forwarded}}}");
        }
    }

    private static StatementHost.Hosted? EmitDeclaredField(
        Property property, string name, string typeName, CSharpWriter writer, DiagnosticBag diagnostics, bool deferInitializer, StructType? self)
    {
        if(PackedEmitter.EmitMember(property, property.Modifiers with { Accessibility = ProgramModel.Model.Enums.Accessibility.Private }, property.Type, writer, name))
        {
            return null;
        }

        var isStatic = property.Modifiers.IsStatic;
        var modifiers = $"{BackingStorage.Accessibility(property)} {(isStatic ? "static " : (self ?? property.DeclaringType) is { IsReadonly: true } ? "readonly " : "")}";

        var initializer = StaticDefaults.Initializer(property);
        if(deferInitializer || initializer is null || (!isStatic && DefaultWitnesses.Deferred(initializer, property.DeclaringType)))
        {
            var stamp = !deferInitializer && isStatic && initializer is null ? StructStamp.ForStaticStorage(property.Type, diagnostics) : null;
            writer.WriteLine($"{modifiers}{typeName} {name}{(stamp is null ? "" : $" = {stamp}")};");
            return null;
        }

        writer.Write($"{modifiers}{typeName} {name} = ");
        var hosted = EmitInitializer(property, initializer, ConstructionLowering.TracksPropertyStorage(property) && !ConstructionLowering.TracksStructProperty(property), writer, diagnostics);
        writer.Append(";");
        writer.AppendLine();
        return hosted;
    }

    private static StatementHost.Hosted? EmitInitializer(
        Property property, Expression initializer, bool tracked, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var instance = tracked && !property.Modifiers.IsStatic;
        var flag = tracked && property.Modifiers.IsStatic ? ConstructionLowering.PropertyState(property) : null;
        var ending = ChainGuards.InitializerCall(property, TypeNameEmitter.Emit(property.Type));
        writer.Append(ending ?? "");
        if(instance)
        {
            writer.Append($"{ConstructionLowering.Runtime()}.StageInitializer<{TypeNameEmitter.Emit(property.Type)}>(");
        }

        var hosted = StatementHost.Emit(initializer, $"__Initialize{BackingStorage.MemberName(property)}", property.Type, [], writer, diagnostics, flag, constructionValue: instance);
        if(instance)
        {
            writer.Append(")");
        }

        writer.Append(ending is null ? "" : ")");

        return hosted;
    }

    private static string InlineAccessors(Property property, AccessorAccess access, bool init)
    {
        var parts = new List<string>(2);

        if(property.Getter is { } getter)
        {
            parts.Add(AccessorEmitter.EmitBodiless(getter, isSetter: false, access.Getter));
        }

        if(property.Setter is { } setter)
        {
            parts.Add(AccessorEmitter.EmitBodiless(setter, isSetter: true, access.Setter, init));
        }

        return string.Join(" ", parts);
    }

    private static void EmitAccessors(
        Property property, bool readonlyGetter, string? storage, CSharpWriter writer, DiagnosticBag diagnostics, StructType? self, bool memberReadonly, bool tracked, AccessorAccess access, bool init)
    {
        if(property.Getter is { } getter && !AsyncPromotion.IsPromoted(getter))
        {
            if(tracked && getter.IsAuto)
            {
                var header = AccessorEmitter.Header(getter, isSetter: false, isReadonly: readonlyGetter, access.Getter);
                TrackedPropertyEmitter.EmitGetter(header, property, storage ?? "field", writer);
            }
            else if(storage is not null && AccessorEmitter.IsBodiless(getter))
            {
                AccessorEmitter.EmitOverStorage(getter, isSetter: false, readonlyGetter, storage, writer, access.Getter);
            }
            else
            {
                AccessorEmitter.Emit(getter, property, isSetter: false, readonlyGetter, writer, diagnostics, property.Type, access.Getter, self: self, memberReadonly: memberReadonly);
            }
        }

        if(property.Setter is { } setter && !AsyncPromotion.IsPromoted(setter))
        {
            if(setter.IsAuto && (tracked || TrackedPropertyEmitter.Replaces(property)))
            {
                var header = AccessorEmitter.Header(setter, isSetter: true, isReadonly: false, access.Setter, init);
                TrackedPropertyEmitter.EmitSetter(header, property, storage ?? "field", writer);
            }
            else if(storage is not null && AccessorEmitter.IsBodiless(setter))
            {
                AccessorEmitter.EmitOverStorage(setter, isSetter: true, isReadonly: false, AbsorbedStorage.Declared(property) ?? storage, writer, access.Setter, init);
            }
            else
            {
                AccessorEmitter.Emit(setter, property, isSetter: true, isReadonly: false, writer, diagnostics, access: access.Setter, self: self, memberReadonly: memberReadonly, init: init);
            }
        }
    }
}