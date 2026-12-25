using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal sealed partial class UnsafeReach
{
    [ThreadStatic]
    private static MemberType? writer;

    public static bool IsAbsorbed => current is { absorbs: true };

    public static AbsorbingScope Absorbing(MemberType type, DiagnosticBag diagnostics)
    {
        var scope = new AbsorbingScope(absorber, hiding);
        absorber = null;
        hiding = Hiding(type, diagnostics);
        if(current is null or { isApart: true } && type is StructType { BaseType: not null } home)
        {
            IMistType itself = home.TypeParametersList.Count == 0 ? home : new ConstructedType(home, home.TypeParametersList);
            absorber = new UnsafeReach(home, itself, itself, "Absorbed", diagnostics, absorbs: true);
        }

        return scope;
    }

    public static void EmitAbsorbed(CSharpWriter writer)
    {
        absorber?.Emit(writer);
        hiding?.Emit(writer);
    }

    /// <summary>
    /// Entered only for a member whose body reaches something C# refuses from the absorbing struct, so every other
    /// absorbed member is written as it is on the struct that declares it.
    /// </summary>
    public static IDisposable? Within(MemberType? declaring, params IEnumerable<object?> bodies)
    {
        if(current is { isApart: false } || absorber is not { } reach || declaring is null || ReferenceEquals(declaring, reach.home))
        {
            return null;
        }

        var scope = new WrittenScope(writer, current);
        writer = declaring;
        current = bodies.OfType<object>().SelectMany(BodyWalker.DescendantsAndSelf).Any(reach.IsRefused) ? reach : current;
        return scope;
    }

    /// <summary>
    /// The type a static of a type around the absorbed body's own declaration is named through, open as that body writes
    /// it, for the path the body is emitted under to close. Null where the bare name still means it, the absorbing
    /// struct lying inside the same closing.
    /// </summary>
    public static IMistType? EnclosingOwner(MemberType declaring)
    {
        if(writer is null || absorber is not { } reach || DerivesFrom(reach.home, declaring) || Around(writer, declaring) is not { } around)
        {
            return null;
        }

        var open = Itself(around.Place);
        return reach.Encloses(around.Place) && ConversionRelation.IsIdentity(open, TypeNameEmitter.Closed(open)) ? null : around.Closing;
    }

    internal static (MistType Place, IMistType Closing)? Around(MemberType writer, MemberType declaring)
    {
        for(var place = writer.DeclaringType; place is not null; place = place.DeclaringType)
        {
            if(DerivesFrom(place, declaring))
            {
                return (place, ClosedOwner(declaring, Itself(place)));
            }
        }

        return null;
    }

    private static IMistType Itself(MistType type)
    {
        return IsWithinGeneric(type)
            ? new ConstructedType(type, ((MemberType)type).TypeParametersList, type.DeclaringType is { } outer ? Itself(outer) as ConstructedType : null)
            : type;
    }

    public static bool Refuses(PropertyPattern pattern, PropertySubpattern subpattern)
    {
        return current is { absorbs: true } reach && reach.IsRefused(pattern, subpattern);
    }

    public static bool Refuses(ListPattern list)
    {
        return current is { absorbs: true } reach && reach.IsRefused(list);
    }

    public static bool Refuses(Property count, Expression receiver)
    {
        return current is { absorbs: true } reach && !reach.Reaches(reach.Used(count, reads: true, writes: false), false, count.DeclaringType, reach.Held(receiver));
    }

    public static string? Count(ListPattern list, string location)
    {
        return current is { absorbs: true } reach && list.Count is { DeclaringType: { } declaring } count
            && !reach.Reaches(reach.Used(count, reads: true, writes: false), false, declaring, list.NarrowedType)
            ? $"{reach.accessors.Property(count, Owner(declaring, false, list.NarrowedType, reach.result), isSetter: false)}({location})"
            : null;
    }

    public static string? Element(ListPattern list, Indexer? indexer, string location, string position)
    {
        return current is { absorbs: true } reach && indexer is { DeclaringType: { } declaring }
            && !reach.Reaches(reach.Used(indexer, reads: true, writes: false), false, declaring, list.NarrowedType)
            ? $"{reach.accessors.Indexer(indexer, Owner(declaring, false, list.NarrowedType, reach.result), isSetter: false)}({location}, {position})"
            : null;
    }

    public static IEnumerable<object?> Bodies(params IEnumerable<PropertyAccessor?> accessors)
    {
        return accessors.SelectMany(accessor => new object?[] { accessor?.Body, accessor?.ExpressionBody });
    }

    private bool IsRefused(object node)
    {
        return node switch
        {
            FieldReferenceExpression { Field: var field } => !Reaches(field.Modifiers.Accessibility, field.Modifiers.IsStatic, field.DeclaringType, receiver),
            PropertyReferenceExpression { Property: var property } => IsRefused(property, receiver),
            MemberAccessExpression { Member: FieldResult { Field: var field } } access
                => !Reaches(field.Modifiers.Accessibility, field.Modifiers.IsStatic, field.DeclaringType, Held(access.Receiver)),
            MemberAccessExpression { Member: PropertyResult { Property: var property } } access => IsRefused(property, Held(access.Receiver)),
            InvocationExpression { Method: { } method, Receiver: MemberAccessExpression access } => IsRefused(method, Held(access.Receiver)),
            InvocationExpression { Method: { } method, Receiver: MethodReferenceExpression } => !Copies(method) && IsRefused(method, receiver),
            FunctionReferenceExpression { Method: var method, Receiver: { } bound } => IsRefused(method, Held(bound)),
            FunctionReferenceExpression { Method: var method } => !Copies(method) && IsRefused(method, receiver),
            IndexExpression { Indexer: { } indexer } index => IsRefused(indexer, Held(index.Receiver))
                || (index.FromEnd is { Count: var count } && IsRefused(count, Held(index.Receiver))),
            NewExpression creation => (creation.Constructor is { DeclaringType: ConcreteType owner } constructor
                    && !Reaches(constructor.Modifiers.Accessibility, isStatic: true, owner, null))
                || (Definition(creation.Type) is MemberType created && creation.Initializer.Any(entry => entry.Member is { } member && !Reaches(member, created))),
            PropertyPattern pattern => pattern.Subpatterns.Any(subpattern => IsRefused(pattern, subpattern)),
            ListPattern list => IsRefused(list),
            _ => false,
        };
    }

    private bool IsRefused(PropertyPattern pattern, PropertySubpattern subpattern)
    {
        return subpattern.Member switch
        {
            FieldResult { Field: var field } => !Reaches(field.Modifiers.Accessibility, field.Modifiers.IsStatic, field.DeclaringType, pattern.NarrowedType),
            PropertyResult { Property: var property } => IsRefused(property, pattern.NarrowedType),
            _ => false,
        };
    }

    private bool IsRefused(ListPattern list)
    {
        return (list.Count is { } count && IsRefused(count, list.NarrowedType))
            || new[] { list.Indexer, list.Slice?.Indexer }.OfType<Indexer>().Any(indexer => IsRefused(indexer, list.NarrowedType));
    }

    private bool IsRefused(Indexer indexer, IMistType receiverType)
    {
        return !Reaches(Narrowest(indexer), false, indexer.DeclaringType, receiverType);
    }

    private bool IsRefused(Method method, IMistType receiverType)
    {
        return !Reaches(method.Modifiers.Accessibility, method.Modifiers.IsStatic, method.DeclaringType, receiverType);
    }

    private bool IsRefused(Property property, IMistType receiverType)
    {
        return !Reaches(Narrowest(property), property.Modifiers.IsStatic, property.DeclaringType, receiverType);
    }

    private bool Copies(Method method)
    {
        return absorbs && method.DeclaringType is StructType declaring && DerivesFrom(home, declaring);
    }

    private bool Absorbed(Accessibility accessibility, bool isStatic, MemberType? declaring, IMistType? receiverType)
    {
        return declaring is StructType && (accessibility is Accessibility.Protected
            || (isStatic ? StaticHolders.Keeps(declaring) : receiverType is not null && ReferenceEquals(Definition(receiverType), home) && DerivesFrom(home, declaring)));
    }

    private IMistType Held(Expression held)
    {
        return absorbs && held is ThisExpression ? receiver : held.Type;
    }

    private Accessibility Used(Property property, Expression use)
    {
        var writes = ReferenceEquals(use, stored);
        return Used(property, reads: !writes || IsAuto(property), writes);
    }

    private Accessibility Used(Property property, bool reads, bool writes)
    {
        return absorbs ? Narrowest(reads ? property.Getter : null, writes ? property.Setter : null, property.Modifiers.Accessibility) : Narrowest(property);
    }

    private Accessibility Used(Indexer indexer, bool reads, bool writes)
    {
        return absorbs ? Narrowest(reads ? indexer.Getter : null, writes ? indexer.Setter : null, indexer.Modifiers.Accessibility) : Narrowest(indexer);
    }

    private sealed class WrittenScope(MemberType? outer, UnsafeReach? entered) : IDisposable
    {
        public void Dispose()
        {
            writer = outer;
            current = entered;
        }
    }

    internal readonly struct AbsorbingScope(UnsafeReach? outer, UnsafeReach? hidden) : IDisposable
    {
        public void Dispose()
        {
            absorber = outer;
            hiding = hidden;
        }
    }
}