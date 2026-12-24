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

    /// <summary>
    /// The groups a struct takes from the structs it inherits, nearest first.
    /// </summary>
    public static IEnumerable<PackedGroup> Inherited(ConcreteType type)
    {
        var seen = new HashSet<ConcreteType>(ReferenceEqualityComparer.Instance) { type };
        for(var ancestor = Declaration(type.BaseType); ancestor is not null && seen.Add(ancestor); ancestor = Declaration(ancestor.BaseType))
        {
            foreach(var group in ancestor.PackedGroups)
            {
                yield return group;
            }
        }
    }

    private static ConcreteType? Declaration(MistType? type)
    {
        return type as ConcreteType ?? (type as ConstructedType)?.Definition as ConcreteType;
    }
}