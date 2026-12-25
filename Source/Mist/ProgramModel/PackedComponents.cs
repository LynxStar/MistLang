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

    /// <summary>
    /// The field of a packed region that <paramref name="expression"/> reads in place. A property ends the path, because
    /// reading one gives a copy. <paramref name="self"/> replaces the type that wrote the body where another inherits it.
    /// </summary>
    public static Expression? Root(Expression expression, IMistType? self = null)
    {
        return expression switch
        {
            ImplicitConversionExpression { Operator: null } conversion => Root(conversion.Operand, self),
            MemberAccessExpression access when Root(access.Receiver, self) is { } parent => IsField(expression) ? parent : null,
            _ => IsField(expression) && IsPacked(expression, self) ? expression : null,
        };
    }

    public static Expression? Written(Expression target, IMistType? self = null)
    {
        if(target is ImplicitConversionExpression { Operator: null } conversion)
        {
            return Written(conversion.Operand, self);
        }

        if(!IsStoredProperty(target))
        {
            return Root(target, self);
        }

        return target is MemberAccessExpression access && Root(access.Receiver, self) is { } parent ? parent : IsPacked(target, self) ? target : null;
    }

    private static bool IsField(Expression expression)
    {
        return expression is BackingFieldReferenceExpression { Property.Modifiers.IsStatic: false } || Member(expression) is Field { Modifiers.IsStatic: false };
    }

    private static bool IsStoredProperty(Expression expression)
    {
        return expression is PropertyReferenceExpression or MemberAccessExpression && Member(expression) is Property
        {
            Modifiers.IsStatic: false, HasBackingStorage: true, Getter: null or { IsAuto: true }, Setter: null or { IsAuto: true },
        };
    }

    private static bool IsPacked(Expression expression, IMistType? self)
    {
        var receiver = expression switch
        {
            MemberAccessExpression { Receiver: not ThisExpression } access => access.Receiver.Type,
            MemberAccessExpression access => self ?? access.Receiver.Type,
            FieldReferenceExpression field => self ?? field.ImplicitReceiver,
            PropertyReferenceExpression property => self ?? property.ImplicitReceiver,
            BackingFieldReferenceExpression backing => self ?? backing.Property.DeclaringType,
            _ => self,
        };
        return Member(expression) is { } member && PackedStorage.Region(member, receiver) is not null;
    }
}