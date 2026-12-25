using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Flow;

internal sealed record LocalStoragePath(LocalVariable Local, LocalStoragePath? Receiver = null, Field? Field = null, int? ElementIndex = null)
{
    public string Name => Receiver is null ? Local.Name : $"{Receiver.Name}.{Field?.Name ?? TupleType.PositionalName(ElementIndex!.Value + 1)}";

    public object? Key => (object?)Field ?? ElementIndex;

    public static LocalStoragePath? Of(Expression expression)
    {
        return expression switch
        {
            LocalReferenceExpression local => new LocalStoragePath(local.Local),
            SpreadExpression spread => Of(spread.Operand),
            MemberAccessExpression { IsConditional: false, Member: FieldResult { Field.Modifiers.IsStatic: false } field } access
                when IsValueType(access.Receiver.Type) && Of(access.Receiver) is { } receiver
                => Member(receiver, access.Receiver.Type, field.Field),
            _ => null,
        };
    }

    internal static IReadOnlyList<object> Keys(IMistType type, Field field)
    {
        if(field.StorageSource is { } aggregate && field.StorageElementIndex is { } projection)
        {
            return [.. Keys(type, aggregate), projection];
        }

        var named = type as NamedTupleType;
        var tuple = named?.Underlying ?? type as TupleType;
        if(tuple?.DeclaredIndex(field, named?.ElementNames) is { } index)
        {
            var canonical = tuple.PositionalFields[index];
            var storage = ValueStorage.Describe(tuple).Fields.FirstOrDefault(slot => ReferenceEquals(slot.Field, canonical));
            if(storage is not null)
            {
                return [storage.TupleElementIndex is { } position ? position : canonical];
            }
        }

        return [field];
    }

    private static LocalStoragePath Member(LocalStoragePath receiver, IMistType type, Field field)
    {
        return Keys(type, field).Aggregate(receiver, (path, key) => new LocalStoragePath(receiver.Local, path, key as Field, key as int?));
    }

    private static bool IsValueType(IMistType type)
    {
        return type is StructType or ConstructedType { Definition: StructType } or ITupleType;
    }
}