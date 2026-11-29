using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// Which expressions an exchange operator may name (ownership-v3 Requirement 8.2), and when a take names one
/// location twice. A property or an indexer is refused even when it returns by reference, and so is a call
/// that does: the operand must be named from this scope, so a path is followed down to the local, parameter,
/// <c>this</c> or type it starts from. Two operands are the same location only when that follows from their
/// shape alone, a ref local read as the location it was bound to: an index is compared only when both are one
/// literal or one local. One operand holds another when the other is reached through a field or an element of it.
/// </summary>
internal static class ExchangeDecision
{
    public static (Expression Read, string Writer)? Stale(Expression target, IEnumerable<WrittenPath> writes, Func<LocalVariable, Expression?>? referent = null)
    {
        var written = writes.ToList();
        var resolve = referent ?? (_ => null);

        for(var read = Receiver(Normalized(target, resolve)) is { } first ? Normalized(first, resolve) : null; read is not null;
            read = Receiver(read) is { } next ? Normalized(next, resolve) : null)
        {
            if(read is ThisExpression || !OwnedSlots.IsOwnedValue(read.Type))
            {
                continue;
            }

            foreach(var write in written.Where(write => Reaches(write, read, referent)))
            {
                return (read, write.Writer);
            }
        }

        return null;
    }

    private static bool Reaches(WrittenPath write, Expression read, Func<LocalVariable, Expression?>? referent)
    {
        if(write.Field is null)
        {
            return write.Holder is null or ThisExpression ? Rooted(read)
                : (write.Inclusive && SameLocation(write.Holder, read, referent)) || Holds(write.Holder, read, referent);
        }

        for(var current = (Expression?)read; current is not null; current = Receiver(current))
        {
            if(!write.Inclusive && ReferenceEquals(current, read))
            {
                continue;
            }

            var named = current switch
            {
                MemberAccessExpression { Member: FieldResult found, Receiver: var holder } when ReferenceEquals(found.Field, write.Field)
                    => write.Holder is null ? holder is ThisExpression : SameLocation(write.Holder, holder, referent),
                FieldReferenceExpression found when ReferenceEquals(found.Field, write.Field) => write.Holder is null or ThisExpression,
                _ => false,
            };

            if(named)
            {
                return true;
            }
        }

        return false;
    }

    private static bool Rooted(Expression read)
    {
        var current = read;

        while(Receiver(current) is { } receiver)
        {
            current = receiver;
        }

        return current is ThisExpression or FieldReferenceExpression { Field.Modifiers.IsStatic: false };
    }

    public static string? NotAnOperand(Expression operand)
    {
        return operand switch
        {
            PropertyReferenceExpression { Property: var property } => $"property '{property.Name}'",
            MemberAccessExpression { Member: PropertyResult { Property: var property } } => $"property '{property.Name}'",
            ExtensionPropertyAccessExpression { Property: var property } => $"extension property '{property.Name}'",
            IndexExpression index when !IsElement(index) => $"the indexer of '{TypeDisplay.Mist(index.Receiver.Type)}'",
            InvocationExpression { Method: { } method } => $"the result of '{method.Name}'",
            InvocationExpression => "the result of a call",
            _ => StorageLocations.NotAssignable(operand) ?? Unnamed(operand),
        };
    }

    public static bool SameLocation(Expression left, Expression right, Func<LocalVariable, Expression?>? referent = null)
    {
        referent ??= _ => null;
        var (first, second) = (Normalized(left, referent), Normalized(right, referent));

        if(StaticField(first) is { } one && StaticField(second) is { } other)
        {
            return ReferenceEquals(one, other);
        }

        return (first, second) switch
        {
            (LocalReferenceExpression a, LocalReferenceExpression b) => ReferenceEquals(a.Local, b.Local),
            (ThisExpression, ThisExpression) => true,
            (TypeReferenceExpression a, TypeReferenceExpression b) => ReferenceEquals(a.ReferencedType, b.ReferencedType),
            (BackingFieldReferenceExpression a, BackingFieldReferenceExpression b) => ReferenceEquals(a.Property, b.Property),
            (MemberAccessExpression { Member: FieldResult a } x, MemberAccessExpression { Member: FieldResult b } y)
                => ReferenceEquals(a.Field, b.Field) && SameLocation(x.Receiver, y.Receiver, referent),
            (FieldReferenceExpression a, FieldReferenceExpression b) => ReferenceEquals(a.Field, b.Field),
            (FieldReferenceExpression a, MemberAccessExpression { Member: FieldResult b, Receiver: ThisExpression }) => ReferenceEquals(a.Field, b.Field),
            (MemberAccessExpression { Member: FieldResult a, Receiver: ThisExpression }, FieldReferenceExpression b) => ReferenceEquals(a.Field, b.Field),
            (IndexExpression a, IndexExpression b) when IsElement(a) && IsElement(b) => SameIndex(a.Index, b.Index, referent) && SameLocation(a.Receiver, b.Receiver, referent),
            _ => false,
        };
    }

    /// <summary>
    /// The value a store, replace or take moves into <paramref name="target"/> that holds the target at some depth, read
    /// through a selection, a cast and an elided clone: moving the holder ends the place being written, so the object would
    /// own itself (ownership-v3 Invariant 1). A clone that stays is a new object and holds nothing.
    /// </summary>
    public static Expression? HolderStored(Expression target, Expression value, LocalOwnership locals, Func<LocalVariable, Expression?>? referent = null)
    {
        foreach(var selected in locals.Selected(value))
        {
            var leaf = OwnershipAnalyzer.Unwrapped(selected);
            if(leaf is not CloneExpression && OwnedSlots.IsOwnedValue(leaf.Type)
                && (Holds(leaf, target, referent) || (leaf is ThisExpression && Normalized(target, referent ?? (_ => null)) is FieldReferenceExpression { Field.Modifiers.IsStatic: false })))
            {
                return leaf;
            }
        }

        return null;
    }

    public static bool Holds(Expression holder, Expression held, Func<LocalVariable, Expression?>? referent = null)
    {
        referent ??= _ => null;
        var current = Normalized(held, referent);

        while(Receiver(current) is { } receiver)
        {
            current = Normalized(receiver, referent);
            if(SameLocation(holder, current, referent))
            {
                return true;
            }
        }

        return false;
    }

    private static Expression? Receiver(Expression operand)
    {
        return Normalized(operand, _ => null) switch
        {
            MemberAccessExpression { Member: FieldResult { Field.Modifiers.IsStatic: false }, Receiver: var receiver } => receiver,
            IndexExpression element when IsElement(element) => element.Receiver,
            _ => null,
        };
    }

    private static string? Unnamed(Expression operand)
    {
        var root = operand;

        while(root is MemberAccessExpression { Member: FieldResult } || (root is IndexExpression element && IsElement(element)))
        {
            root = root is MemberAccessExpression access ? access.Receiver : ((IndexExpression)root).Receiver;
        }

        return root is LocalReferenceExpression or ThisExpression or FieldReferenceExpression or BackingFieldReferenceExpression
            or TypeReferenceExpression or ErrorExpression or UnresolvedExpression
            ? null
            : $"storage reached through {StorageLocations.NotALocation(root) ?? "a computed value"}";
    }

    private static bool IsElement(IndexExpression index)
    {
        return index.Indexer is null && StorageLocations.HoldsElements(index.Receiver.Type);
    }

    private static Field? StaticField(Expression operand)
    {
        return operand switch
        {
            FieldReferenceExpression { Field: { Modifiers.IsStatic: true } field } => field,
            MemberAccessExpression { Member: FieldResult { Field: { Modifiers.IsStatic: true } field } } => field,
            _ => null,
        };
    }

    private static Expression Normalized(Expression operand, Func<LocalVariable, Expression?> referent)
    {
        return operand switch
        {
            ImplicitConversionExpression { Operator: null } conversion => Normalized(conversion.Operand, referent),
            LocalReferenceExpression { Local: { Parameter: null } alias } when referent(alias) is { } aliased => Normalized(aliased, referent),
            _ => operand,
        };
    }

    private static bool SameIndex(Expression left, Expression right, Func<LocalVariable, Expression?> referent)
    {
        return (Normalized(left, referent), Normalized(right, referent)) switch
        {
            (LiteralExpression a, LiteralExpression b) => a.Value is not null && Equals(a.Value, b.Value),
            (LocalReferenceExpression a, LocalReferenceExpression b) => ReferenceEquals(a.Local, b.Local),
            _ => false,
        };
    }
}

internal readonly record struct WrittenPath(Expression? Holder, Field? Field, bool Inclusive, string Writer, bool Ends = false);