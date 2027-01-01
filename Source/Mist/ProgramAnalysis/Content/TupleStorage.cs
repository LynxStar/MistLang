using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Content;

internal static class TupleStorage
{
    public static bool IsNestedTupleElement(Expression expression)
    {
        return SourcePlace.Of(expression) is { Field: not null, Receiver: { Type: ITupleType tuple } receiver }
            && (receiver is MemberAccessExpression { Receiver.Type: ITupleType } || tuple.ElementTypes.Any(type => type is ITupleType))
            && IsTupleStorage(receiver);
    }

    private static bool IsTupleStorage(Expression expression)
    {
        var place = SourcePlace.Of(expression);
        return place.Receiver is null or ThisExpression or TypeReferenceExpression
            ? place.Field is not null || place.Property is { Getter: null or { IsAuto: true } }
            : place is { Field: not null, Receiver: { Type: ITupleType } receiver } && IsTupleStorage(receiver);
    }

    public static Field? Projection(MemberAccessExpression access)
    {
        if(SourcePlace.Of(access) is { Conditional: false, Failed: false, Field.Modifiers.IsRef: false, CanonicalField: { } field })
        {
            if(PositionalFields(access.Receiver.Type).Contains(field))
            {
                return field;
            }
        }

        return null;
    }

    public static LocalVariable? ByValueLocal(Expression expression)
    {
        return SourcePlace.Of(expression) is { Local: { IsRef: false, Parameter: null or { Modifier: { IsRef: false, Direction: ByRefDirection.None } } } local }
            && Requirement.Unrefined(local.Type) is ITupleType ? local : null;
    }

    public static bool IsByValuePlace(Expression expression)
    {
        return expression is MemberAccessExpression access && Projection(access) is not null
            ? IsByValuePlace(access.Receiver)
            : ByValueLocal(expression) is { IsReceiver: false };
    }

    public static IReadOnlyList<Field> PositionalFields(IMistType type)
    {
        return Requirement.Unrefined(type) switch
        {
            TupleType tuple => tuple.PositionalFields,
            NamedTupleType named => named.Underlying.PositionalFields,
            _ => [],
        };
    }

    public static Field PositionalField(IMistType receiver, Field field)
    {
        return Requirement.Unrefined(receiver) is NamedTupleType named && named.Fields.Contains(field)
            && SourcePlace.TupleField(named, field) is { } projection ? projection.Field : field;
    }
}