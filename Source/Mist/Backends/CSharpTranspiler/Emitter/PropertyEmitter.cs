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
        var remaining = asyncGetter ? property.Setter : asyncSetter ? property.Getter : null;
        var ownModifiers = remaining is { Accessibility: ProgramModel.Model.Enums.Accessibility.Private }
            ? property.Modifiers with { Accessibility = remaining.Accessibility } : property.Modifiers;
        var memberReadonly = emitReadonly || (asyncSetter && readonlyGetter);
        var closing = property.ImplementedClosing;
        var modifiers = MemberModifierEmitter.Emit(closing is null ? ownModifiers : ownModifiers with { Accessibility = ProgramModel.Model.Enums.Accessibility.Public }, memberReadonly, fillsNativeSlot);
        var typeName = TypeNameEmitter.Emit(property.Type);
        var name = closing is null ? IdentifierSpelling.Of(property.Name) : QualifiedCall.HiddenName(property);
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

        var hosted = storage is null ? null : EmitDeclaredField(property, storage, typeName, writer, diagnostics, deferInitializer);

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

        if(!tracked && AccessorEmitter.IsBodiless(property.Getter) && AccessorEmitter.IsBodiless(property.Setter))
        {
            writer.Write($"{declaration} {{ {InlineAccessors(property, init)} }}");
        }
        else
        {
            writer.WriteLine(declaration);
            writer.WriteLine("{");
            writer.Indent();
            EmitAccessors(property, readonlyGetter && !asyncSetter, storage, writer, diagnostics, self, memberReadonly, tracked, init);
            writer.Dedent();

            // Written by hand rather than through CSharpWriter.Block, whose closing brace ends its
            // line, because an initializer has to follow that brace on the same line.
            writer.Write("}");
        }

        if(!deferInitializer && storage is null && property.Initializer is { } initializer && (property.Modifiers.IsStatic || !DefaultWitnesses.Deferred(initializer, property.DeclaringType)))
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

        if(closing is not null)
        {
            var forwarded = (property.Getter is null ? "" : $"get => this.{name}; ") + (property.Setter is null ? "" : $"set => this.{name} = value; ");
            writer.WriteLine($"{typeName} {MethodEmitter.ExplicitName(closing, property.Name)} {{ {forwarded}}}");
        }
    }

    private static StatementHost.Hosted? EmitDeclaredField(
        Property property, string name, string typeName, CSharpWriter writer, DiagnosticBag diagnostics, bool deferInitializer)
    {
        var isStatic = property.Modifiers.IsStatic;
        var modifiers = isStatic ? "private static " : property.DeclaringType is { IsReadonly: true } ? "private readonly " : "private ";

        if(deferInitializer || property.Initializer is null || (!isStatic && DefaultWitnesses.Deferred(property.Initializer, property.DeclaringType)))
        {
            var stamp = !deferInitializer && isStatic && property.Initializer is null ? StructStamp.ForStaticStorage(property.Type, diagnostics) : null;
            writer.WriteLine($"{modifiers}{typeName} {name}{(stamp is null ? "" : $" = {stamp}")};");
            return null;
        }

        writer.Write($"{modifiers}{typeName} {name} = ");
        var hosted = EmitInitializer(property, property.Initializer, ConstructionLowering.TracksPropertyStorage(property) && !ConstructionLowering.TracksStructProperty(property), writer, diagnostics);
        writer.Append(";");
        writer.AppendLine();
        return hosted;
    }

    private static StatementHost.Hosted? EmitInitializer(
        Property property, Expression initializer, bool tracked, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var instance = tracked && !property.Modifiers.IsStatic;
        var flag = tracked && property.Modifiers.IsStatic ? ConstructionLowering.PropertyState(property) : null;
        if(instance)
        {
            writer.Append($"{ConstructionLowering.Runtime()}.StageInitializer<{TypeNameEmitter.Emit(property.Type)}>(");
        }

        var hosted = StatementHost.Emit(initializer, $"__Initialize{property.Name}", property.Type, [], writer, diagnostics, flag, constructionValue: instance);
        if(instance)
        {
            writer.Append(")");
        }

        return hosted;
    }

    private static string InlineAccessors(Property property, bool init)
    {
        var parts = new List<string>(2);

        if(property.Getter is { } getter)
        {
            parts.Add(AccessorEmitter.EmitBodiless(getter, isSetter: false));
        }

        if(property.Setter is { } setter)
        {
            parts.Add(AccessorEmitter.EmitBodiless(setter, isSetter: true, init: init));
        }

        return string.Join(" ", parts);
    }

    private static void EmitAccessors(
        Property property, bool readonlyGetter, string? storage, CSharpWriter writer, DiagnosticBag diagnostics, StructType? self, bool memberReadonly, bool tracked, bool init)
    {
        if(property.Getter is { } getter && !AsyncPromotion.IsPromoted(getter))
        {
            if(tracked && getter.IsAuto)
            {
                var header = AccessorEmitter.Header(getter, isSetter: false, isReadonly: readonlyGetter, sole: AsyncPromotion.IsPromoted(property.Setter));
                TrackedPropertyEmitter.EmitGetter(header, property, storage ?? "field", writer);
            }
            else if(storage is not null && AccessorEmitter.IsBodiless(getter))
            {
                AccessorEmitter.EmitOverStorage(getter, isSetter: false, readonlyGetter, storage, writer, sole: AsyncPromotion.IsPromoted(property.Setter));
            }
            else
            {
                AccessorEmitter.Emit(getter, property, isSetter: false, readonlyGetter, writer, diagnostics, property.Type, sole: AsyncPromotion.IsPromoted(property.Setter), self: self, memberReadonly: memberReadonly);
            }
        }

        if(property.Setter is { } setter && !AsyncPromotion.IsPromoted(setter))
        {
            if(tracked && setter.IsAuto)
            {
                var header = AccessorEmitter.Header(setter, isSetter: true, isReadonly: false, sole: AsyncPromotion.IsPromoted(property.Getter), init: init);
                TrackedPropertyEmitter.EmitSetter(header, property, storage ?? "field", writer);
            }
            else if(storage is not null && AccessorEmitter.IsBodiless(setter))
            {
                AccessorEmitter.EmitOverStorage(setter, isSetter: true, isReadonly: false, storage, writer, sole: AsyncPromotion.IsPromoted(property.Getter), init: init);
            }
            else
            {
                AccessorEmitter.Emit(setter, property, isSetter: true, isReadonly: false, writer, diagnostics, sole: AsyncPromotion.IsPromoted(property.Getter), self: self, memberReadonly: memberReadonly, init: init);
            }
        }
    }
}