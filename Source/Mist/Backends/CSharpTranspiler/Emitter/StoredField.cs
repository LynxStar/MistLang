using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// Where C# stores a field. An element of a pack is stored in the tuple its declaration holds, and the member emitted
/// under the element's own name is a property, which C# gives no reference to.
/// </summary>
internal static class StoredField
{
    public static string Name(Field field)
    {
        return IdentifierSpelling.Of(Of(field).Name) + Element(field);
    }

    public static Field Of(Field field)
    {
        return field.StorageSource ?? field;
    }

    public static string Element(Field field)
    {
        return field is { StorageSource: not null, StorageElementIndex: { } index } ? $".{TupleType.PositionalName(index + 1)}" : "";
    }
}