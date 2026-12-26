using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static class StaticEnumFields
{
    private const string Helper = "ǀEnumStorage";

    public static bool Needs(IMistType type)
    {
        return ((type as ConstructedType)?.Definition ?? type) is StructType { IsSupplied: false, ClrMetadataName: null } definition
            && !Defaultability.StatesAZero(definition) && definition.FieldsList.Exists(NeedsDefault) && !Stampability.IsStampable(type);
    }

    private static bool NeedsDefault(Field field)
    {
        return !field.Modifiers.IsStatic && EnumClosings.Declared(field.Type) is { Assembly.HasMistSource: true } declared
            && declared.MembersList.Exists(member => member.IsDefault) && !DeclaredZero.Holds(field.Type);
    }

    public static string? Initializer(IMistType type)
    {
        return Needs(type) ? $"{TypeNameEmitter.Emit(type)}.{Helper}.ǀCreate()" : null;
    }

    // A factory on the struct itself runs its static constructor. A nested type can write private fields without triggering it.
    public static void Emit(StructType type, CSharpWriter writer)
    {
        if(!Needs(type))
        {
            return;
        }

        writer.WriteBlankLine();
        writer.WriteLine($"internal static class {Helper}");
        using(writer.Block())
        {
            var self = TypeEmitter.EmitOwnName(type);
            writer.WriteLine($"internal static {self} ǀCreate()");
            using(writer.Block())
            {
                writer.WriteLine($"var ǀvalue = default({self});");
                foreach(var field in type.FieldsList.Where(NeedsDefault))
                {
                    var target = $"ǀvalue.{IdentifierSpelling.Of(field.Name)}";
                    if(FieldEmitter.IsReadonly(field, type.IsReadonly))
                    {
                        target = $"{TypeNames.Of("System.Runtime.CompilerServices.Unsafe")}.AsRef(in {target})";
                    }

                    writer.WriteLine($"{target} = {DefaultSynthesis.Expression(field.Type)};");
                }

                writer.WriteLine("return ǀvalue;");
            }
        }
    }
}