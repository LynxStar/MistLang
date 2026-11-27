using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// Which expressions an exchange operator may name (ownership-v3 Requirement 8.2), and when a take names one
/// location twice. A property or an indexer is refused even when it returns by reference, and so is a call
/// that does: the operand must be named from this scope, so a path is followed down to the local, parameter,
/// <c>this</c> or type it starts from. Two operands are the same location only when that follows from their
/// shape alone: an index is compared only when both are one literal or one local.
/// </summary>
internal static class ExchangeDecision
{
    public static string? NotAnOperand(Expression operand)
    {
        return operand switch
        {
            PropertyReferenceExpression { Property: var property } => $"property '{property.Name}'",
            MemberAccessExpression { Member: PropertyResult { Property: var property } } => $"property '{property.Name}'",
            ExtensionPropertyAccessExpression { Property: var property } => $"extension property '{property.Name}'",
            IndexExpression { Indexer: not null } index => $"the indexer of '{TypeDisplay.Mist(index.Receiver.Type)}'",
            InvocationExpression { Method: { } method } => $"the result of '{method.Name}'",
            InvocationExpression => "the result of a call",
            _ => StorageLocations.NotAssignable(operand) ?? Unnamed(operand),
        };
    }

    public static bool SameLocation(Expression left, Expression right)
    {
        return (Normalized(left), Normalized(right)) switch
        {
            (LocalReferenceExpression a, LocalReferenceExpression b) => ReferenceEquals(a.Local, b.Local),
            (ThisExpression, ThisExpression) => true,
            (TypeReferenceExpression a, TypeReferenceExpression b) => ReferenceEquals(a.ReferencedType, b.ReferencedType),
            (BackingFieldReferenceExpression a, BackingFieldReferenceExpression b) => ReferenceEquals(a.Property, b.Property),
            (MemberAccessExpression { Member: FieldResult a } x, MemberAccessExpression { Member: FieldResult b } y)
                => ReferenceEquals(a.Field, b.Field) && SameLocation(x.Receiver, y.Receiver),
            (FieldReferenceExpression a, FieldReferenceExpression b) => ReferenceEquals(a.Field, b.Field),
            (FieldReferenceExpression a, MemberAccessExpression { Member: FieldResult b, Receiver: ThisExpression }) => ReferenceEquals(a.Field, b.Field),
            (MemberAccessExpression { Member: FieldResult a, Receiver: ThisExpression }, FieldReferenceExpression b) => ReferenceEquals(a.Field, b.Field),
            (IndexExpression { Indexer: null } a, IndexExpression { Indexer: null } b) => SameIndex(a.Index, b.Index) && SameLocation(a.Receiver, b.Receiver),
            _ => false,
        };
    }

    private static string? Unnamed(Expression operand)
    {
        var root = operand;

        while(root is MemberAccessExpression { Member: FieldResult } or IndexExpression { Indexer: null })
        {
            root = root is MemberAccessExpression access ? access.Receiver : ((IndexExpression)root).Receiver;
        }

        return root is LocalReferenceExpression or ThisExpression or FieldReferenceExpression or BackingFieldReferenceExpression
            or TypeReferenceExpression or ErrorExpression or UnresolvedExpression
            ? null
            : $"storage reached through {StorageLocations.NotALocation(root) ?? "a computed value"}";
    }

    private static Expression Normalized(Expression operand)
    {
        return operand is ImplicitConversionExpression { Operator: null } conversion ? Normalized(conversion.Operand) : operand;
    }

    private static bool SameIndex(Expression left, Expression right)
    {
        return (Normalized(left), Normalized(right)) switch
        {
            (LiteralExpression a, LiteralExpression b) => a.Value is not null && Equals(a.Value, b.Value),
            (LocalReferenceExpression a, LocalReferenceExpression b) => ReferenceEquals(a.Local, b.Local),
            _ => false,
        };
    }
}