using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel;

internal static class PackedComponents
{
    public static object? Member(Expression expression)
    {
        return expression switch
        {
            BackingFieldReferenceExpression backing => backing.Property,
            FieldReferenceExpression field => field.Field,
            PropertyReferenceExpression property => property.Property,
            MemberAccessExpression { Member: FieldResult field } => field.Field,
            MemberAccessExpression { Member: PropertyResult property } => property.Property,
            _ => null,
        };
    }

    public static Expression? Root(Expression expression)
    {
        if(expression is MemberAccessExpression access && Root(access.Receiver) is { } parent)
        {
            return parent;
        }

        if(Member(expression) is { } member && PackedStorage.Region(member) is not null)
        {
            return expression;
        }

        return expression switch
        {
            MemberAccessExpression reached => Root(reached.Receiver),
            ImplicitConversionExpression { Operator: null } conversion => Root(conversion.Operand),
            _ => null,
        };
    }
}