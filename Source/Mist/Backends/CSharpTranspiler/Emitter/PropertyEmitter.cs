using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Model.Members;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static class PropertyEmitter
{
    public static void Emit(
        Property property, bool emitReadonly, bool readonlyGetter, CSharpWriter writer, DiagnosticBag diagnostics,
        bool hides = false, bool deferInitializer = false)
    {
        if(IntrinsicCloneEmitter.Forwards(property.Modifiers, property.DeclaringType))
        {
            IntrinsicCloneEmitter.EmitProperty(property, writer);
            return;
        }

        using var constructionScope = property.Modifiers.IsStatic ? ConstructorWitnesses.NativeScope() : null;
        var modifiers = MemberModifierEmitter.Emit(property.Modifiers, emitReadonly, NativeSlotFills.Fills(property));
        var typeName = TypeNameEmitter.Emit(property.Type);
        var declaration = $"{modifiers}{(hides ? "new " : "")}{typeName} {IdentifierSpelling.Of(property.Name)}";
        var storage = BackingStorage.DeclaredField(property);
        var hosted = storage is null ? null : EmitDeclaredField(property, storage, typeName, writer, diagnostics, deferInitializer);

        AttributeEmitter.EmitLines(property.DeclaredAttributesList, writer, diagnostics);

        if(AccessorEmitter.IsBodiless(property.Getter) && AccessorEmitter.IsBodiless(property.Setter))
        {
            writer.Write($"{declaration} {{ {InlineAccessors(property)} }}");
        }
        else
        {
            writer.WriteLine(declaration);
            writer.WriteLine("{");
            writer.Indent();
            EmitAccessors(property, readonlyGetter, storage, writer, diagnostics);
            writer.Dedent();

            // Written by hand rather than through CSharpWriter.Block, whose closing brace ends its
            // line, because an initializer has to follow that brace on the same line.
            writer.Write("}");
        }

        if(!deferInitializer && storage is null && property.Initializer is { } initializer && (property.Modifiers.IsStatic || !DefaultWitnesses.Deferred(initializer, property.DeclaringType)))
        {
            writer.Append(" = ");
            hosted = StatementHost.Emit(initializer, $"__Initialize{property.Name}", property.Type, [], writer, diagnostics);
            writer.Append(";");
        }
        else if(!deferInitializer && storage is null && property is { Initializer: null, HasBackingStorage: true, Modifiers.IsStatic: true } && StructStamp.ForStaticStorage(property.Type, diagnostics) is { } stamp)
        {
            writer.Append($" = {stamp};");
        }

        writer.AppendLine();
        StatementHost.EmitMethods(hosted is null ? [] : [hosted], writer, diagnostics);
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
        var hosted = StatementHost.Emit(property.Initializer, $"__Initialize{property.Name}", property.Type, [], writer, diagnostics);
        writer.Append(";");
        writer.AppendLine();
        return hosted;
    }

    private static string InlineAccessors(Property property)
    {
        var parts = new List<string>(2);

        if(property.Getter is { } getter)
        {
            parts.Add(AccessorEmitter.EmitBodiless(getter, isSetter: false));
        }

        if(property.Setter is { } setter)
        {
            parts.Add(AccessorEmitter.EmitBodiless(setter, isSetter: true));
        }

        return string.Join(" ", parts);
    }

    private static void EmitAccessors(
        Property property, bool readonlyGetter, string? storage, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(property.Getter is { } getter)
        {
            if(storage is not null && AccessorEmitter.IsBodiless(getter))
            {
                AccessorEmitter.EmitOverStorage(getter, isSetter: false, readonlyGetter, storage, writer);
            }
            else
            {
                AccessorEmitter.Emit(getter, property, isSetter: false, readonlyGetter, writer, diagnostics, property.Type);
            }
        }

        if(property.Setter is { } setter)
        {
            if(storage is not null && AccessorEmitter.IsBodiless(setter))
            {
                AccessorEmitter.EmitOverStorage(setter, isSetter: true, isReadonly: false, storage, writer);
            }
            else
            {
                AccessorEmitter.Emit(setter, property, isSetter: true, isReadonly: false, writer, diagnostics);
            }
        }
    }
}