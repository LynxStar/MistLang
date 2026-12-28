using Mist.ProgramAnalysis.Content;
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
        return SourcePlace.Of(expression) switch
        {
            { Local: { } local } => new LocalStoragePath(local),
            { Site: SpreadExpression spread } => Of(spread.Operand),
            { Conditional: false, Field: { Modifiers.IsStatic: false } field, Receiver: { } holder }
                when IsValueType(holder.Type) && Of(holder) is { } receiver => Member(receiver, holder.Type, field),
            _ => null,
        };
    }

    internal static IReadOnlyList<object> Keys(IMistType type, Field field)
    {
        if(field.StorageSource is { } aggregate && field.StorageElementIndex is { } projection)
        {
            return [.. Keys(type, aggregate), projection];
        }

        if(SourcePlace.TupleField(type, field) is var (index, canonical))
        {
            var tuple = (type as NamedTupleType)?.Underlying ?? (TupleType)type;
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