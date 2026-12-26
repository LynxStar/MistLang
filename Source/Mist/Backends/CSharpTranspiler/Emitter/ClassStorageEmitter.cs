using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static class ClassStorageEmitter
{
    public static void Emit(ClassType type, CSharpWriter writer, DiagnosticBag diagnostics, ref bool anyEmitted)
    {
        foreach(var member in InEmissionOrder(type))
        {
            if(member is Field field && !StaticHolders.IsHeld(field, type))
            {
                FieldEmitter.Emit(field, type.IsReadonly, writer, diagnostics);
                anyEmitted = true;
            }
            else if(member is Property property && !StaticHolders.IsHeld(property, type))
            {
                TypeEmitter.SeparateMember(writer, ref anyEmitted);
                PropertyEmitter.Emit(property, emitReadonly: false, readonlyGetter: false, writer, diagnostics);
            }
        }
    }

    internal static IEnumerable<object> InEmissionOrder(ClassType type)
    {
        if(!type.PropertiesList.Exists(HasStaticInitializer))
        {
            return StaticDefaultOrder.Of(type.FieldsList);
        }

        var fields = type.FieldsList.Select(field =>
            (Offset: field.DeclarationNode?.Span.Start ?? int.MinValue, Member: (object)field));
        var properties = type.PropertiesList.Where(HasStaticInitializer).Select(property =>
            (Offset: property.DeclarationNode?.Span.Start ?? int.MaxValue, Member: (object)property));

        return StaticDefaultOrder.Of(fields.Concat(properties).OrderBy(entry => entry.Offset).Select(entry => entry.Member));
    }

    public static bool HasStaticInitializer(Property property)
    {
        return property.Modifiers.IsStatic && (StaticDefaults.Initializer(property) is not null
            || (property.HasBackingStorage && StaticEnumFields.Needs(property.Type)));
    }
}