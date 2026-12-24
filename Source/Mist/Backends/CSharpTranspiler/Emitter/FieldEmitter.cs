using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static class FieldEmitter
{
    public static void Emit(Field field, bool inReadonlyType, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var modifiers = field.Modifiers with { Accessibility = MemberAccessibility.Of(field.Modifiers.Accessibility, field.DeclaringType, field) };
        Emit(field, field.Type, modifiers, inReadonlyType, writer, diagnostics);
    }

    public static void Emit(
        FlattenedField field, StructType self, bool inReadonlyType, CSharpWriter writer, DiagnosticBag diagnostics, bool deferInitializer = false)
    {
        using var inherited = TypeEmitter.Substituting(field.Path);
        var modifiers = field.Field.Modifiers with { Accessibility = MemberAccessibility.Of(field.Accessibility, self, field.Field) };
        using var reached = UnsafeReach.Within(field.Field.DeclaringType, field.Field.Initializer);
        Emit(field.Field, field.Type, modifiers, inReadonlyType, writer, diagnostics, deferInitializer);
    }

    public static bool IsReadonly(Field field, bool inReadonlyType)
    {
        return field.Modifiers.IsReadonly || inReadonlyType;
    }

    private static void Emit(
        Field field,
        IMistType type,
        MemberModifiers modifiers,
        bool inReadonlyType,
        CSharpWriter writer,
        DiagnosticBag diagnostics,
        bool deferInitializer = false)
    {
        if(modifiers.IsRef)
        {
            throw new InvalidOperationException(
                $"ICE: ref field '{field.Name}' reached emission; {nameof(DeclarationModifierDiagnostics.RefOnField)} refuses it at its declaration.");
        }

        using var constructionScope = modifiers.IsStatic ? ConstructorWitnesses.NativeScope() : null;
        var tracksConstruction = ConstructionLowering.Tracks(field, TypeNameEmitter.Closed(type));
        var tracksInstance = ConstructionLowering.TracksInstance(field, TypeNameEmitter.Closed(type));
        if(tracksConstruction)
        {
            ConstructionLowering.EmitFieldState(field, isStatic: true, writer);
        }

        AttributeEmitter.EmitLines(field.DeclaredAttributesList, writer, diagnostics);

        // A readonly type's modifier reaches every field it declares: C# REFUSES a writable instance
        // field on a readonly struct (CS8340), and has no `readonly class`, so on a class the field is
        // the only place the type's readonly-ness survives emission.
        var emittedModifiers = MemberModifierEmitter.Emit(
            modifiers with { Accessibility = UnionSpecialization.StorageAccessibility(field, modifiers.Accessibility) },
            emitReadonly: IsReadonly(field, inReadonlyType));
        var typeName = TypeNameEmitter.Emit(type);
        if(PackedEmitter.Owns(field, modifiers))
        {
            PackedEmitter.EmitField(field, emittedModifiers, typeName, writer);
            return;
        }

        if(deferInitializer || field.Initializer is null || (!modifiers.IsStatic && DefaultWitnesses.Deferred(field.Initializer, field.DeclaringType)))
        {
            // AllowNull admits CLR-zero storage without an initializer that can reset earlier static writes.
            if(field.Initializer is null && field.DeclaringType is ClassType
                && !TypeNameEmitter.IsValueKind(type)
                && Defaultability.IsUndecided(TypeNameEmitter.Closed(type)))
            {
                writer.WriteLine($"[{TypeNames.Attribute("System.Diagnostics.CodeAnalysis.AllowNull")}]");
            }

            var stamp = !deferInitializer && modifiers.IsStatic && field.Initializer is null ? StructStamp.ForStaticStorage(type, diagnostics) : null;
            writer.WriteLine($"{emittedModifiers}{typeName} {IdentifierSpelling.Of(field.Name)}{(stamp is null ? "" : $" = {stamp}")};");
            if(tracksInstance)
            {
                ConstructionLowering.EmitFieldState(field, isStatic: false, writer);
                ConstructorInitializers.EmitTrackedSetter(field, type, writer);
            }

            return;
        }

        writer.Write($"{emittedModifiers}{typeName} {IdentifierSpelling.Of(field.Name)} = ");
        var ending = ChainGuards.InitializerCall(field, typeName);
        writer.Append(ending ?? "");
        var runtime = tracksInstance ? ConstructionLowering.Runtime() : null;
        if(runtime is not null)
        {
            writer.Append($"{runtime}.StageInitializer<{typeName}>(");
        }

        var construction = tracksConstruction ? ConstructionLowering.FieldName(field) : null;
        var hosted = StatementHost.Emit(field.Initializer, $"__Initialize{field.Name}", type, [], writer, diagnostics,
            construction, constructionValue: tracksInstance);
        if(runtime is not null)
        {
            writer.Append(")");
        }

        writer.Append(ending is null ? ";" : ");");
        writer.AppendLine();
        if(runtime is not null)
        {
            // Consecutive declaration initializers transfer the state before any further user code runs.
            ConstructionLowering.EmitFieldState(field, isStatic: false, writer, $"{runtime}.TakeInitializerState()");
            ConstructorInitializers.EmitTrackedSetter(field, type, writer);
        }

        StatementHost.EmitMethods(hosted is null ? [] : [hosted], writer, diagnostics);
    }
}