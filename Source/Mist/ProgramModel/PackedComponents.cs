using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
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

    private static bool IsStored(Expression expression)
    {
        return Member(expression) is Field or Property { HasBackingStorage: true, Getter: null or { IsAuto: true }, Setter: null or { IsAuto: true } };
    }

    public static Expression? Root(Expression expression)
    {
        if(expression is MemberAccessExpression access && Root(access.Receiver) is { } parent)
        {
            return IsStored(expression) ? parent : null;
        }

        if(Member(expression) is { } member && PackedStorage.Region(member) is not null)
        {
            return expression;
        }

        return expression switch
        {
            ImplicitConversionExpression { Operator: null } conversion => Root(conversion.Operand),
            _ => null,
        };
    }
}