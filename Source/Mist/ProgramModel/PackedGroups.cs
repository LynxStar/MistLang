using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel;

/// <summary>
/// What the rest of the compiler asks about packed groups without reading a layout.
/// </summary>
internal static class PackedGroups
{
    public static bool IsStorage(Field field)
    {
        return field.DeclaringType is ConcreteType { PackedGroups.Count: > 0 } owner && owner.PackedGroups.Exists(group => ReferenceEquals(group.Storage, field));
    }

    public static string AsPlace(Property field)
    {
        return $"packed field '{field.Name}', which shares its storage with the other fields of its group";
    }
}