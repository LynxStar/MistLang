using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// How a member reached through a closing that holds <c>unknown</c> is reached statically through the nominal base
/// <see cref="SlotBases"/> gives its declaration (runtime-dependent-values design, <em>Two routes</em>). A member
/// a class or an abstract inherits from a type whose closing the receiver fixes is reached on that type, as on any
/// value of it; any other member is answered through the base by a forwarder each carrier type implements, its types
/// read with the declaration's dependent parameters unknown. A struct holds every member it inherits itself and its
/// box is no ancestor struct, so all of a struct's members are forwarded. A field is forwarded as the reference to it, so it
/// is read, written and lent by location as a field is, unless its type names a dependent parameter, which no
/// reference the base declares can spell; that field is forwarded as a value.
/// </summary>
internal static class BaseMembers
{
    public static Reach? Of(object node)
    {
        return node switch
        {
            InvocationExpression { Receiver: MemberAccessExpression { Receiver: not TypeReferenceExpression } callee, Method: { Modifiers.IsStatic: false, DeclaringBlock: null } method } call
                => Reached(method, Present(callee), call.ReceiverPath),

            FunctionReferenceExpression { Receiver: { } receiver and not TypeReferenceExpression, Method: { Modifiers.IsStatic: false, DeclaringBlock: null } method } reference
                => Reached(method, receiver.Type, reference.ReceiverPath),

            MemberAccessExpression { Receiver: not TypeReferenceExpression, Member: FieldResult { Field.Modifiers.IsStatic: false } found } access
                => Reached(found.Field, Present(access), found.BaseConstructions),

            MemberAccessExpression { Receiver: not TypeReferenceExpression, Member: PropertyResult { Property.Modifiers.IsStatic: false } found } access
                when InstanceSlotReads.Through(access) is null
                => Reached(found.Property, Present(access), found.BaseConstructions),

            IndexExpression { Indexer: { Modifiers.IsStatic: false } indexer, Slice: null } index
                => Reached(indexer, index.Receiver.Type, index.ReceiverPath),

            _ => null,
        };
    }

    public static MemberAccessExpression? CountRead(IndexExpression index, Expression receiver)
    {
        return index.FromEnd is { Count: { DeclaringType: { } owner } count } counted
            ? new MemberAccessExpression(index.Node, receiver, count.Name, count.Type, member: new PropertyResult(count, owner, counted.CountPath))
            : null;
    }

    public static Reach? PatternRead(IMistType matched, PropertySubpattern subpattern)
    {
        return PatternRead(matched, subpattern.Member);
    }

    private static Reach? PatternRead(IMistType matched, LookupResult member)
    {
        if(SlotBases.Asked(matched) is not { Definition: MemberType definition } closing
            || definition.TypeParametersList.Exists(SlotRoutes.IsValueRouted))
        {
            return null;
        }

        return member switch
        {
            FieldResult { Field.Modifiers.IsStatic: false } found => PatternReach(closing, Canonical(found.Field), found.BaseConstructions),
            PropertyResult { Property.Modifiers.IsStatic: false } found => PatternReach(closing, Canonical(found.Property), found.BaseConstructions),
            _ => null,
        };
    }

    public static bool PatternCanReadFrom(IMistType definition, PropertyPattern property)
    {
        return property.Subpatterns.All(subpattern => subpattern.Member switch
        {
            FieldResult field => onPath(field.DeclaringType, field.BaseConstructions),
            PropertyResult member => onPath(member.DeclaringType, member.BaseConstructions),
            _ => true,
        });

        bool onPath(IMistType owner, IReadOnlyList<ConstructedType> path)
        {
            return ReferenceEquals(owner, definition) || path.Any(step => ReferenceEquals(step.Definition, definition));
        }
    }

    private static Reach PatternReach(ConstructedType closing, object member, IReadOnlyList<ConstructedType> path)
    {
        if(ReferenceEquals(DeclaringType(member), closing.Definition))
        {
            return new Reach(member, closing, null, InPattern: true);
        }

        // Binding can keep the derived type in a conjunction, so its member path may start above the tested base.
        var relative = path.ToList().FindIndex(step => ReferenceEquals(step.Definition, closing.Definition));
        return new Reach(member, closing, relative < 0 ? path : path.Skip(relative + 1).ToList(), InPattern: true);
    }

    public static string PatternName(PropertyPattern pattern, PropertySubpattern subpattern)
    {
        var matched = SlotBases.Matched(pattern);
        return PatternForwarder(matched, subpattern.Member)
            ?? (subpattern.Member is PropertyResult { Property: var property } ? QualifiedCall.Name(matched, property) : null)
            ?? TupleMemberNames.Shared(matched, subpattern.Member)
            ?? IdentifierSpelling.Of(subpattern.MemberName);
    }

    public static string? PatternForwarder(IMistType matched, LookupResult member)
    {
        return PatternRead(matched, member) is { } reach
            && SlotBases.Has((MemberType)reach.Closing.Definition)
                ? SlotBases.Forwarder((MemberType)reach.Closing.Definition, reach.Member)
                : null;
    }

    public static IEnumerable<(Reach Reach, IMistType? Type, bool MethodGroup)> PatternReads(ListPattern list)
    {
        return PatternReads(list, SlotBases.Matched(list));
    }

    /// <summary>
    /// What a list pattern reads through a nominal base: the count, the indexer of its elements, and the range indexer or
    /// the method of its slice. Empty where the matched type is not answered by one, or the target supplies the reads.
    /// </summary>
    public static IEnumerable<(Reach Reach, IMistType? Type, bool MethodGroup)> PatternReads(ListPattern list, IMistType matched)
    {
        if(list is not { Indexer: { } indexer, CountMember: { } count } || PatternRead(matched, count) is not { } counted)
        {
            yield break;
        }

        yield return (counted, count.Property.Type, false);
        yield return (Declared(counted.Closing, Canonical(indexer)), indexer.Type, false);

        if(list.Slice?.Indexer is { } range)
        {
            yield return (Declared(counted.Closing, Canonical(range)), range.Type, false);
        }

        if(list.Slice?.Method is { } method)
        {
            yield return (Declared(counted.Closing, Canonical(method)), method.ReturnType, false);
        }
    }

    public static string? PatternForwarder(ListPattern list, Method method)
    {
        return PatternReads(list).Select(read => read.Reach).FirstOrDefault(reach => ReferenceEquals(reach.Member, Canonical(method))) is { } reach
            && SlotBases.Has((MemberType)reach.Closing.Definition)
                ? SlotBases.Forwarder((MemberType)reach.Closing.Definition, reach.Member)
                : null;
    }

    private static Reach Declared(ConstructedType closing, object member)
    {
        return PatternReach(closing, member, DeclaringType(member) is { } owner && closing.Definition is MemberType definition ? Ancestry.PathTo(definition, owner) ?? [] : []);
    }

    private static Reach? Reached(object member, IMistType? receiver, IReadOnlyList<ConstructedType> path)
    {
        if(receiver is not null && ConversionRelation.Unrefined(receiver) is TypeParameter && path.Count > 0)
        {
            return SlotBases.Asked(path[0]) is { } constraint ? new Reach(Canonical(member), constraint, [.. path.Skip(1)], ThroughConstraint: true) : null;
        }

        return SlotBases.Asked(receiver) is { } closing ? new Reach(Canonical(member), closing, path) : null;
    }

    /// <summary>The type the member is reached on, or null where the base forwards it.</summary>
    public static IMistType? Owner(Reach reach)
    {
        var definition = (MemberType)reach.Closing.Definition;

        if(reach.InPattern || definition is StructType || (reach.ThroughConstraint && definition is AbstractType)
            || DeclaringType(reach.Member) is not { } owner || ReferenceEquals(owner, definition))
        {
            return null;
        }

        IMistType closing;

        if(reach.Path is { Count: > 0 } path)
        {
            closing = TypeSubstitution.ForPath(reach.Closing, [.. path.Take(path.Count - 1)], interner: null).Apply(path[^1], interner: null);
        }
        else if(owner.TypeParametersList.Count == 0)
        {
            closing = owner;
        }
        else
        {
            return null;
        }

        return HoldsUnknown(closing) ? null : closing;
    }

    public static bool UsesConstraint(IMistType? receiver, Reach reach)
    {
        return reach.ThroughConstraint && reach.Closing.Definition is AbstractType
            && receiver is not null && TypeNameEmitter.Closed(receiver) is TypeParameter;
    }

    public static string? MarkerArgument(Reach reach)
    {
        return Owner(reach) is null && SlotBases.ConstraintMarker((MemberType)reach.Closing.Definition, reach.Member) is { } marker
            ? $"default({SlotBases.Spelled(reach.Closing)}.{marker})"
            : null;
    }

    /// <summary>The owner as a carrier type of the declaration sees it, where its members are answered.</summary>
    public static IMistType Carried(MemberType definition, object member, IReadOnlyList<ConstructedType>? path)
    {
        var owner = DeclaringType(member) ?? definition;

        if(path is not { Count: > 0 })
        {
            return ReferenceEquals(owner, definition) ? new ConstructedType(definition, definition.TypeParametersList) : owner;
        }

        return TypeSubstitution.ForPath(Self(definition), [.. path.Take(path.Count - 1)], interner: null).Apply(path[^1], interner: null);
    }

    /// <summary>The member's own types as a carrier type of the declaration reads them.</summary>
    public static TypeSubstitution Inner(MemberType definition, IReadOnlyList<ConstructedType>? path)
    {
        return TypeSubstitution.ForPath(Self(definition), path, interner: null);
    }

    /// <summary>The declaration's dependent parameters unknown, which is how the base reads every type.</summary>
    public static TypeSubstitution Unknown(MemberType definition)
    {
        var dependent = SlotBases.Unknowable(definition).ToList();
        return TypeSubstitution.ForParameters(dependent, [.. dependent.Select(_ => (IMistType?)UnknownType.Instance)]);
    }

    public static bool IsSlotted(MemberType definition, IMistType type, IReadOnlyList<ConstructedType>? path)
    {
        var dependent = SlotBases.Unknowable(definition).ToHashSet(ReferenceEqualityComparer.Instance);
        return TypeParameterOccurrences.In(Inner(definition, path).Apply(type, interner: null)).Any(dependent.Contains);
    }

    public static bool IsWritable(Field field)
    {
        return field is { Modifiers.IsReadonly: false } && field.DeclaringType is not { IsReadonly: true };
    }

    public static MemberType? DeclaringType(object member)
    {
        return member switch
        {
            Field field => field.DeclaringType,
            Property property => property.DeclaringType,
            Method method => method.DeclaringType,
            Indexer indexer => indexer.DeclaringType,
            _ => null,
        };
    }

    public static object Canonical(object member)
    {
        return member switch
        {
            Method method => method.SourceDeclaration ?? method,
            Field field when field.DeclaringType is ConcreteType owner => owner.FieldsList.Find(declared => declared.Name == field.Name) ?? field,
            Property property when property.DeclaringType is { } owner => owner.PropertiesList.Find(declared => declared.Name == property.Name) ?? property,
            _ => member,
        };
    }

    public static IMistType? Present(MemberAccessExpression access)
    {
        var type = access.Receiver.Type;
        return access.IsConditional && OptionalUnion.InnerType(type) is { } inner ? inner : type;
    }

    private static ConstructedType Self(MemberType definition)
    {
        return new ConstructedType(definition, definition.TypeParametersList);
    }

    private static bool HoldsUnknown(IMistType type)
    {
        return type switch
        {
            UnknownType or UnknownValueType => true,
            ConstructedType constructed => constructed.TypeArguments.Any(HoldsUnknown),
            ITupleType tuple => tuple.ElementTypes.Any(HoldsUnknown),
            FunctionType function => function.ParameterTypes.Any(HoldsUnknown) || HoldsUnknown(function.ReturnType),
            UnionType union => union.Constituents.Any(HoldsUnknown),
            _ => false,
        };
    }
}

internal sealed record Reach(
    object Member, ConstructedType Closing, IReadOnlyList<ConstructedType>? Path, bool InPattern = false, bool ThroughConstraint = false);