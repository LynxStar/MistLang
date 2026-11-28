using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// The <c>Drop</c> a container never declared. See <see cref="DropInsertion.SynthesizesDrop"/> for which
/// types get one and why writing none is not the author declining.
/// </summary>
internal static class DropEmitter
{
    public static void Emit(ConcreteType type, CSharpWriter writer, ref bool anyEmitted)
    {
        if(anyEmitted)
        {
            writer.WriteBlankLine();
        }

        anyEmitted = true;

        var inherited = DropInsertion.InheritedDrop(type) is not null && type is not StructType;
        writer.WriteLine($"public {DropInsertion.DropModifier(type)}void Drop()");

        using(writer.Block())
        {
            foreach(var field in Released(type))
            {
                writer.WriteLine(DropInsertion.FieldDrop(field));
            }

            foreach(var property in DropInsertion.DroppableProperties(type))
            {
                writer.WriteLine(DropInsertion.PropertyDrop(property));
            }

            if(inherited)
            {
                writer.WriteLine("base.Drop();");
            }
        }
    }

    /// <summary>
    /// A struct is emitted flattened, every field of its bases copied into it and no base left in C#, so its drop releases the
    /// inherited fields itself, base first as they are laid out.
    /// </summary>
    private static IEnumerable<Field> Released(ConcreteType type)
    {
        if(type is not StructType)
        {
            return DropInsertion.DroppableFields(type);
        }

        var chain = new List<ConcreteType>();
        for(var current = type; current is not null && !chain.Contains(current); current = ((current.BaseType as ConstructedType)?.Definition ?? current.BaseType) as StructType)
        {
            chain.Insert(0, current);
        }

        return chain.SelectMany(DropInsertion.DroppableFields);
    }

    public static TypeValue Declared(ConcreteType type)
    {
        var name = TypeDisplay.Mist(type);
        return DiagnosticSnapshot.Type(type, type.TypeParametersList.Count == 0 ? name : $"{name}<{string.Join(", ", type.TypeParametersList.Select(parameter => parameter.Name))}>");
    }
}