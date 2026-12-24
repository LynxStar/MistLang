using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Packing;

internal enum PackedConversion
{
    ToNumber,
    FromNumber,
}

internal static class PackedConversions
{
    public static PackedConversion? Kind(IMistType from, IMistType to)
    {
        if(from is StructType { Packed: { } source } && to.FullyQualifiedName == source.FullyQualifiedName)
        {
            return PackedConversion.ToNumber;
        }

        return to is StructType { Packed: { } target } && Unrefined(from).FullyQualifiedName == target.FullyQualifiedName
            ? PackedConversion.FromNumber
            : null;
    }

    public static Field? FieldOf(Expression expression)
    {
        var field = expression switch
        {
            MemberAccessExpression { Member: FieldResult found } => found.Field,
            FieldReferenceExpression reference => reference.Field,
            _ => null,
        };

        return field is { Modifiers.IsStatic: false, DeclaringType: StructType { Packed: not null } } ? field : null;
    }

    private static IMistType Unrefined(IMistType type)
    {
        return type switch
        {
            TypeAlias { AliasedType: { } aliased } => Unrefined(aliased),
            RefinedType refined => Unrefined(refined.BaseType),
            _ => type,
        };
    }
}
