using Mist.ProgramModel.Contracts.Types;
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
        return expression is BackingFieldReferenceExpression { Property.Modifiers.IsStatic: false } || Member(expression) is Field { Modifiers.IsStatic: false }
            or Property { Modifiers.IsStatic: false, HasBackingStorage: true, Getter: null or { IsAuto: true }, Setter: null or { IsAuto: true } };
    }

    public static Expression? Root(Expression expression, IMistType? self = null)
    {
        if(expression is MemberAccessExpression access && Root(access.Receiver, self) is { } parent)
        {
            return IsStored(expression) ? parent : null;
        }

        var receiver = expression is MemberAccessExpression reached
            ? reached.Receiver is ThisExpression ? self ?? reached.Receiver.Type : reached.Receiver.Type
            : self;
        if(Member(expression) is { } member && IsStored(expression) && PackedStorage.Region(member, receiver) is not null)
        {
            return expression;
        }

        return expression switch
        {
            ImplicitConversionExpression { Operator: null } conversion => Root(conversion.Operand, self),
            _ => null,
        };
    }
}