using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel;

internal static class BorrowedElements
{
    public static bool IsRelocation(Method? method)
    {
        var declaration = method?.SourceDeclaration ?? method;
        return declaration is not null && IsRelocation(declaration.DeclaringType, declaration.Name, declaration.Modifiers);
    }

    public static bool IsRelocation(MemberType? type, string name, MemberModifiers modifiers)
    {
        return name == "FromSource" && modifiers is { IsIntrinsic: true, IsStatic: true }
            && type?.FullyQualifiedName == WellKnownTypes.Array.FullyQualifiedName;
    }

    public static bool RetainedBacking(Field field)
    {
        return (field.Modifiers.IsReadonly || field.Modifiers.Accessibility == Accessibility.Private) && In(field.Type);
    }

    public static IQualifiedType? Lease(IMistType element)
    {
        if(element is UnionType union)
        {
            return union.Constituents.OfType<IQualifiedType>().FirstOrDefault(part => part.Ownership != OwnershipKind.Owned);
        }

        return element is IQualifiedType { Ownership: OwnershipKind.Borrowed or OwnershipKind.Frozen or OwnershipKind.ReadonlyRef } lease ? lease : null;
    }

    public static IQualifiedType? SelectLease(IMistType element, Expression? value = null)
    {
        if(element is not UnionType union)
        {
            return Lease(element);
        }

        IQualifiedType? match = null;
        foreach(var part in union.Constituents.OfType<IQualifiedType>())
        {
            if(part.Ownership == OwnershipKind.Owned || (value is not null && !TypeIdentity.Same(part.ReferentType, value.Type)))
            {
                continue;
            }

            if(match is not null)
            {
                return null;
            }

            match = part;
        }

        return match;
    }

    public static IMistType EntryTarget(IMistType element, Expression value)
    {
        return value is VoidLiteralExpression || IsOtherAlternative(element, value) ? element : SelectLease(element, value)?.ReferentType ?? element;
    }

    public static bool In(IMistType array)
    {
        return InArray(array) is not null;
    }

    public static IQualifiedType? InArray(IMistType array)
    {
        return Indexability.ArrayElement(array) is { } element ? Lease(element) : null;
    }

    public static IMistType? CaptureTarget(Expression target)
    {
        return target switch
        {
            IndexExpression { Indexer: null } index when In(index.Receiver.Type) => SelectLease(index.Type)?.ReferentType,
            _ when StoredType(target) is { } type and not UnionType => SelectLease(type)?.ReferentType,
            _ => null,
        };
    }

    public static IMistType? AssignedTarget(Expression target, Expression value)
    {
        return target switch
        {
            IndexExpression when Lease(target.Type) is not null => EntryTarget(target.Type, value),
            _ when StoredType(target) is UnionType union && Lease(union) is not null => EntryTarget(union, value),
            _ => null,
        };
    }

    public static bool IsOtherAlternative(IMistType element, Expression value)
    {
        return OtherAlternative(element, value) is not null;
    }

    public static IMistType? OtherAlternative(IMistType element, Expression value)
    {
        if(element is not UnionType union || Lease(element) is null)
        {
            return null;
        }

        while(value is ImplicitConversionExpression { Operator: null } conversion && TypeIdentity.Same(element, conversion.Type))
        {
            value = conversion.Operand;
        }

        return union.Constituents.FirstOrDefault(part => part is not IQualifiedType && TypeIdentity.Same(part, value.Type));
    }

    public static IQualifiedType? DisplacedLoan(Expression slot)
    {
        return slot is IndexExpression { Indexer: null, Slice: null, Type: IQualifiedType { Ownership: OwnershipKind.Borrowed } element } index
            && In(index.Receiver.Type) ? element : null;
    }

    public static IMistType ReplacementType(Expression target, Expression value)
    {
        return target is IndexExpression ? EntryTarget(target.Type, value) : target.Type;
    }

    public static IQualifiedType? ProjectedLease(object storage)
    {
        return storage switch
        {
            Property { IsProjectedStorage: true } property => Lease(property.Type),
            Field { Modifiers.IsStatic: false, DeclaringType: ClassType { DisciplineSlot: { } slot }, Type: IQualifiedType loan }
                when ReferenceEquals(slot, loan.ReferentType) => loan,
            _ => null,
        };
    }

    public static object? DirectStorage(Expression expression)
    {
        return expression switch
        {
            FieldReferenceExpression reference => reference.Field,
            MemberAccessExpression { Member: FieldResult found } => found.Field.StorageSource ?? found.Field,
            PropertyReferenceExpression { Property.IsProjectedStorage: true } reference => reference.Property,
            MemberAccessExpression { Member: PropertyResult { Property.IsProjectedStorage: true } found } => found.Property,
            _ => null,
        };
    }

    public static IMistType? StoredType(Expression expression)
    {
        return DirectStorage(expression) switch
        {
            Field field => field.Type,
            Property property => property.Type,
            _ => null,
        };
    }
}