using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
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

    public static PackedGroup? OnlyGroup(IMistType? type)
    {
        return Declaration(type as MistType) is StructType { BaseType: null, BaseUnresolved: false, IsRef: false, PackedGroups: [var group] } owner
            && owner.FieldsList.TrueForAll(field => field.Modifiers.IsStatic || ReferenceEquals(field, group.Storage))
            && !owner.PropertiesList.Exists(property => !property.Modifiers.IsStatic && property.HasBackingStorage)
            ? group
            : null;
    }

    public static bool CompareAsNumbers(IMistType left, IMistType right)
    {
        return OnlyGroup(left) is not null && ConversionRelation.IsIdentity(left, right);
    }

    public static PackedConversion? Conversion(IMistType operand, IMistType target)
    {
        if(OnlyGroup(operand) is { } from && ConversionRelation.IsIdentity(from.Storage.Type, target))
        {
            return PackedConversion.ToNumber;
        }

        return OnlyGroup(target) is not null && IntegralConstant.IsIntegral(ConversionRelation.Unrefined(operand))
            ? PackedConversion.FromNumber
            : null;
    }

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

internal enum PackedConversion
{
    ToNumber,
    FromNumber,
}