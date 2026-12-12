using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Refinements;

internal static class TupleStorage
{
    public static Field? Projection(MemberAccessExpression access)
    {
        if(access is { IsConditional: false, IsFailed: false, Member: FieldResult { Field: { Modifiers.IsRef: false } selected } })
        {
            var field = PositionalField(access.Receiver.Type, selected);
            if(PositionalFields(access.Receiver.Type).Contains(field))
            {
                return field;
            }
        }

        return null;
    }

    public static LocalVariable? ByValueLocal(Expression expression)
    {
        return expression is LocalReferenceExpression
        { Local: { IsRef: false, Parameter: null or { Modifier: { IsRef: false, Direction: ByRefDirection.None } } } local }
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
        if(Requirement.Unrefined(receiver) is NamedTupleType named && named.Fields.Contains(field) && !named.Underlying.PositionalFields.Contains(field))
        {
            for(var i = 0; i < named.ElementNames.Count; i++)
            {
                if(named.ElementNames[i] == field.Name)
                {
                    return named.Underlying.PositionalFields[i];
                }
            }
        }

        return field;
    }
}