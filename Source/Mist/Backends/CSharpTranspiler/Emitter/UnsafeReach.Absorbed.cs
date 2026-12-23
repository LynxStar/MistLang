using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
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
    public static bool IsAbsorbed => current is { absorbs: true };

    public static AbsorbingScope Absorbing(MemberType type, DiagnosticBag diagnostics)
    {
        var scope = new AbsorbingScope(absorber, hiding);
        absorber = null;
        hiding = Hiding(type, diagnostics);
        if(current is null && type is StructType { BaseType: not null } home)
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
        if(current is not null || absorber is not { } reach || declaring is null || ReferenceEquals(declaring, reach.home)
            || !bodies.OfType<object>().SelectMany(BodyWalker.DescendantsAndSelf).Any(reach.IsRefused))
        {
            return null;
        }

        current = reach;
        return reach;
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

    internal readonly struct AbsorbingScope(UnsafeReach? outer, UnsafeReach? hidden) : IDisposable
    {
        public void Dispose()
        {
            absorber = outer;
            hiding = hidden;
        }
    }
}