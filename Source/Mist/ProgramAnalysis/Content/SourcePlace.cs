using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Content;

// The open end of a path. Follow Receiver for the preceding hop. A bare name stays bare even when lowering needs Through.
internal readonly record struct SourcePlace(Expression? Site, object? Declaration, Expression? Receiver = null)
{
    public static SourcePlace Of(object? site)
    {
        return site switch
        {
            LocalReferenceExpression local => new(local, local.Local),
            FieldReferenceExpression field => new(field, field.Field),
            PropertyReferenceExpression property => new(property, property.Property),
            BackingFieldReferenceExpression backing => new(backing, backing.Property),
            ExtensionPropertyAccessExpression extension => new(extension, extension.Property, extension.Receiver),
            MemberAccessExpression access => new(access, MemberOf(access.Member), access.Receiver),
            IndexExpression index => new(index, index.Indexer, index.Receiver),
            InvocationExpression call => new(call, call.Signature, Operands.ReceiverOf(call)),
            TypeReferenceExpression type => new(type, type.ReferencedType),
            _ => new(site as Expression, null),
        };
    }

    public static object? MemberOf(LookupResult? member)
    {
        return member switch
        {
            FieldResult field => field.Field,
            PropertyResult property => property.Property,
            TypeResult type => type.Type,
            _ => member,
        };
    }

    public static object? ReadMember(object node)
    {
        return node is PropertySubpattern { IsMemberFailed: false } part ? MemberOf(part.Member) : Of(node).Member;
    }

    public static MemberAccessExpression? ProjectField(PropertySubpattern part, Expression receiver)
    {
        return ReadMember(part) is Field { Modifiers.IsStatic: false }
            ? new MemberAccessExpression(part.Node, receiver, part.MemberName, part.MemberType, member: part.Member) : null;
    }

    public LocalVariable? Local => Declaration as LocalVariable;
    public Field? Field => Declaration as Field;
    public Property? Property => Site is PropertyReferenceExpression or MemberAccessExpression ? Declaration as Property : null;
    public Property? Backing => Site is BackingFieldReferenceExpression ? Declaration as Property : null;
    public Property? Extension => Site is ExtensionPropertyAccessExpression ? Declaration as Property : null;
    public Indexer? Indexer => Declaration as Indexer;
    public IndexExpression? Index => Site as IndexExpression;
    public InvocationExpression? Call => Site as InvocationExpression;
    public Method? Signature => Call?.Signature;
    public bool Self => Site is ThisExpression;
    public bool OnSelf => Receiver is null or ThisExpression;
    public bool Conditional => Site is MemberAccessExpression { IsConditional: true };
    public bool Failed => Site is MemberAccessExpression { IsFailed: true };
    public bool Recovery => Failed || Site is ErrorExpression or UnresolvedExpression or UnboundLambdaExpression or UnboundContextualExpression;
    public object? Member => (object?)Field ?? Property;
    public object? OwnMember => OnSelf ? Member : null;
    public bool OwnFieldTarget => Site is FieldReferenceExpression or MemberAccessExpression { Receiver: ThisExpression };
    public bool OwnPropertyTarget => Site is PropertyReferenceExpression or MemberAccessExpression { Receiver: ThisExpression };
    public bool ConstructedHere => Site is FieldReferenceExpression { Through: null, Field.Modifiers.IsStatic: false }
        or PropertyReferenceExpression { Through: null, Property.Modifiers.IsStatic: false } || (Receiver is ThisExpression && Member is not null);
    public IReadOnlyList<ConstructedType>? BasePath => (Site as MemberAccessExpression)?.Member switch
    {
        FieldResult found => found.BaseConstructions,
        PropertyResult found => found.BaseConstructions,
        _ => null,
    };
    public IMistType? BoundHolder => (Site as MemberAccessExpression)?.BoundReceiverType ?? Receiver?.Type ?? Field?.DeclaringType;
    public object? Holder => (object?)Local ?? (OnSelf ? Field : null);
    public Field? CanonicalField => Field is { } selected && Receiver is { } receiver ? TupleStorage.PositionalField(receiver.Type, selected) : Field;
    public object? Referenced => (object?)Local ?? CanonicalField;
    public Expression? InstanceField => Field is { Modifiers.IsStatic: false } ? Receiver : null;
    public Expression? ValueHolder => InstanceField is { } holder && OwnedTypes.IsValueHolder(holder.Type) ? holder : null;
    public Expression? InstanceReceiver => Property is { Modifiers.IsStatic: false } ? Receiver : InstanceField;
    public IMistType? ImplicitValueOwner => Receiver is null && (Field?.Modifiers.IsStatic ?? Backing?.Modifiers.IsStatic) == false
        && (Field?.DeclaringType ?? Backing?.DeclaringType) is { } owner && OwnedTypes.IsValue(owner) ? owner : null;
    public Expression? Through => Member is not null || Indexer is not null ? Receiver : null;
    public MemberModifiers? Result => Property?.Modifiers ?? Indexer?.Modifiers ?? Signature?.Modifiers;
    public bool ReturnsRef => Result is { IsRef: true };
    public bool RefCall => Call?.Method?.Modifiers.IsRef == true;
    public string? ResultName => Property?.Name ?? Signature?.Name ?? (Indexer is null ? null : "this[]");
    public string? WriteThrough => Signature is null && Result is { IsRef: true } and ({ IsReadonly: false } or { ReturnsReadonlyRef: true } or { IsClrProjected: true })
        ? ResultName : null;
    public bool FixedAddress => Local is { IsRef: false } or { Parameter: not null } || Self || Backing is not null
        || (Field is { Modifiers.IsRef: false } selected && (selected.Modifiers.IsStatic || OnSelf
            || (Receiver is { } holder && OwnedTypes.IsValueHolder(holder.Type) && Of(holder).FixedAddress)));
    public bool IntrinsicElement => Index is { Indexer: null } index && HoldsElements(index.Receiver.Type);
    public bool ArrayElement => Index is { Indexer: null, Slice: null } index
        && Indexability.ArrayElement(index.Receiver.Type) is not null && !Indexability.IsRange(index.Index.Type);
    public TypeParameter? Dependent => Site is MemberAccessExpression && !Conditional && !Failed && Receiver is not TypeReferenceExpression
        && Declaration is TypeParameter { IsDependent: true, IsPack: false } parameter ? parameter : null;

    public LocalVariable? ValueRoot(Func<IMistType, bool> held)
    {
        var current = this;
        while((current.Field is not null || current.Index is { Indexer: null }) && current.Receiver is { } holder && held(holder.Type))
        {
            current = Of(holder);
        }

        return current.Local is { } local && held(local.Type) ? local : null;
    }

    public static Expression FieldRoot(Expression path, bool allowConditional, bool includeStatic = false)
    {
        var root = Operands.Unwrapped(path);
        while(Of(root) is { Field: { } selected, Receiver: { } receiver } place
            && (includeStatic || !selected.Modifiers.IsStatic) && (allowConditional || !place.Conditional))
        {
            root = Operands.Unwrapped(receiver);
        }

        return root;
    }

    public static object? DirectStorage(Expression target, Constructor? constructor)
    {
        var place = Of(target);
        return place.Receiver is TypeReferenceExpression reference
            && constructor is { Modifiers.IsStatic: true, DeclaringType: MemberType owner }
            && NamesCurrentClosing(Ancestry.Unwrap(reference.ReferencedType), owner) ? place.Member : place.OwnMember;
    }

    private static bool NamesCurrentClosing(IMistType written, MemberType owner)
    {
        if(written is not ConstructedType closing)
        {
            return ReferenceEquals(written, owner);
        }

        return ReferenceEquals(closing.Definition, owner) && closing.TypeArguments.SequenceEqual(owner.TypeParametersList)
            && (closing.Enclosing is null
                || (owner.DeclaringType is MemberType enclosing && NamesCurrentClosing(closing.Enclosing, enclosing)));
    }

    public static bool NarrowedReceiver(Expression expression)
    {
        var place = Of(expression);
        return place.Site is LocalReferenceExpression { IsNarrowed: true }
            || (place is { Site: MemberAccessExpression, Receiver: { } receiver } && NarrowedReceiver(receiver));
    }

    public static bool IsThroughThis(Expression access)
    {
        var place = Of(access);
        return place.Self || (place is { Site: MemberAccessExpression, Receiver: { } receiver } && IsThroughThis(receiver));
    }

    public static bool HoldsElements(IMistType receiver)
    {
        return Requirement.Unrefined(receiver) is ConstructedType { Definition.FullyQualifiedName: var name }
            && (name == WellKnownTypes.Array.FullyQualifiedName
                || name == WellKnownTypes.Span.FullyQualifiedName
                || name == WellKnownTypes.ReadOnlySpan.FullyQualifiedName);
    }

    public static (int Index, Field Field)? TupleField(IMistType holder, Field selected)
    {
        var named = holder as NamedTupleType;
        var tuple = named?.Underlying ?? holder as TupleType;
        return tuple?.DeclaredIndex(selected, named?.ElementNames) is { } index ? (index, tuple.PositionalFields[index]) : null;
    }

    public static Expression Unconverted(Expression operand)
    {
        while(operand is ImplicitConversionExpression { Operator: null } conversion)
        {
            operand = conversion.Operand;
        }

        return operand;
    }

    public static SourcePlace Normalized(Expression operand)
    {
        return Of(Unconverted(operand));
    }
}

internal readonly record struct PlaceIndex(bool FromEnd, Expression Offset)
{
    public Int128? Constant => IntegralConstant.Fold(Offset);

    public static PlaceIndex Of(Expression index)
    {
        return index is UnaryExpression { OperatorKind: UnaryOperatorKind.FromEnd } end ? new(true, end.Operand) : new(false, index);
    }
}