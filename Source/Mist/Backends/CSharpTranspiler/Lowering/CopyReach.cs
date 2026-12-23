using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The private and protected members some body reaches in another copy of a generic than the one it is emitted in. Mist
/// admits a member by its declaration, whatever closes it, as C# does for one generic declaration, but the copies of a
/// generic emitted once per closing or once per width are unrelated C# types, so such a member is written internal
/// (<see cref="MemberAccessibility"/>). A bare name passes over an inherited private member to an overload, or to a
/// member of a type around the body, and C# would stop at the widened one. So a private method is written under a
/// generated name (<see cref="OverloadNames"/>), and a static that a widened field or property would hide is named
/// through its type (<see cref="Hides"/>). Through a receiver Mist refuses the private member it finds, and it refuses a
/// field or property a base already declares, so nothing else is passed over.
/// </summary>
internal sealed class CopyReach : IDisposable
{
    [ThreadStatic]
    private static CopyReach? current;

    private readonly Lazy<Dictionary<object, MemberType>> crossed;
    private readonly HashSet<MistType> widened;
    private readonly CopyReach? outer;

    private CopyReach(ProgramModelClass model, IEnumerable<MistType> families)
    {
        widened = new HashSet<MistType>(
            families.GroupBy(family => family, (IEqualityComparer<MistType>)ReferenceEqualityComparer.Instance).Where(widths => widths.Skip(1).Any()).Select(widths => widths.Key),
            ReferenceEqualityComparer.Instance);
        crossed = new Lazy<Dictionary<object, MemberType>>(() => Discover(model));
        outer = current;
    }

    public static IDisposable Enter(ProgramModelClass model, IEnumerable<MistType> families)
    {
        current = new CopyReach(model, families);
        return current;
    }

    public void Dispose()
    {
        current = outer;
    }

    public static bool Crosses(object member)
    {
        return current?.crossed.Value.ContainsKey(member) == true;
    }

    public static IEnumerable<object> Members()
    {
        return current?.crossed.Value.Keys ?? (IEnumerable<object>)[];
    }

    public static bool Hides(IMistType? site, MemberType declaring, string name)
    {
        var hiding = Members().Where(member => member is Field or Property && NameOf(member) == name).Select(Declaring).OfType<ClassType>().ToList();

        if(hiding.Count == 0)
        {
            return false;
        }

        for(var place = (site as ConstructedType)?.Definition as MistType ?? site as MistType; place is not null && !UnsafeReach.DerivesFrom(place, declaring); place = place.DeclaringType)
        {
            if(hiding.Exists(owner => UnsafeReach.DerivesFrom(place, owner)))
            {
                return true;
            }
        }

        return false;
    }

    public static bool IsRenamed(Method method)
    {
        return method is { Modifiers.Accessibility: Accessibility.Private, ImplementedClosing: null } and not (Constructor or Operator or CastOperator);
    }

    private static string? NameOf(object member)
    {
        return (member as Field)?.Name ?? (member as Property)?.Name;
    }

    public static MemberType Declaring(object member)
    {
        return current!.crossed.Value[member];
    }

    private Dictionary<object, MemberType> Discover(ProgramModelClass model)
    {
        var found = new Dictionary<object, MemberType>(ReferenceEqualityComparer.Instance);

        foreach(var root in SourceBodies.Of(model).Where(root => root.Owner is not null))
        {
            foreach(var (member, declaring, receiver) in BodyWalker.DescendantsAndSelf(root.Root).SelectMany(Restricted))
            {
                if(!found.ContainsKey(member) && IsCopied(declaring) && IsAnotherCopy(root.Owner!, declaring, receiver))
                {
                    found[member] = declaring;
                }
            }
        }

        return found;
    }

    private bool IsCopied(MistType declaring)
    {
        for(var type = declaring; type is not null; type = type.DeclaringType)
        {
            if(widened.Contains(type) || (type is MemberType member && UnionSpecialization.InstancesOf(member).Count > 1))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsAnotherCopy(MistType owner, MemberType declaring, IMistType receiver)
    {
        if(UnsafeReach.ClosedOwner(declaring, BodyEmitter.Unaliased(receiver)) is not ConstructedType reached)
        {
            return false;
        }

        for(var place = owner; place is not null; place = place.DeclaringType)
        {
            if(UnsafeReach.DerivesFrom(place, declaring))
            {
                return !Coincide(reached, UnsafeReach.ClosedOwner(declaring, Open(place)));
            }
        }

        return false;
    }

    private static IMistType Open(MistType type)
    {
        return type is MemberType { TypeParametersList: { Count: > 0 } parameters } ? new ConstructedType(type, parameters) : type;
    }

    private static bool Coincide(ConstructedType? reached, IMistType? own)
    {
        for(var definition = (reached?.Definition ?? own) as MistType; reached is not null; reached = reached.Enclosing, definition = definition?.DeclaringType)
        {
            var arguments = own is ConstructedType closed ? closed.TypeArguments : (definition as MemberType)?.TypeParametersList ?? [];

            if(reached.TypeArguments.Count != arguments.Count || !reached.TypeArguments.Zip(arguments).All(pair => IsSame(pair.First, pair.Second)))
            {
                return false;
            }

            own = (own as ConstructedType)?.Enclosing;
        }

        return true;
    }

    private static bool IsSame(IMistType reached, IMistType own)
    {
        return reached is LiftedType { Value: TypePackValue { Elements: [SpreadType { Operand: var operand }] } } && own is not LiftedType
            ? ReferenceEquals(operand, own)
            : ReferenceEquals(reached, own) || ConversionRelation.IsIdentity(reached, own);
    }

    private static IEnumerable<(object Member, MemberType Declaring, IMistType Receiver)> Restricted(object node)
    {
        return Reached(node).Where(use => use.Declaring is not null && use.Levels.Any(level => level is Accessibility.Private or Accessibility.Protected))
            .Select(use => (use.Member, use.Declaring!, use.Receiver));
    }

    private static IEnumerable<Use> Reached(object node)
    {
        return node switch
        {
            AssignmentExpression { Target: MemberAccessExpression { Member: PropertyResult { Property: var property } } written } => [Of(property, property.Setter, written.Receiver.Type)],
            CompoundAssignmentExpression { Target: MemberAccessExpression { Member: PropertyResult { Property: var property } } written } => [Of(property, property.Setter, written.Receiver.Type)],
            AssignmentExpression { Target: IndexExpression { Indexer: { } indexer } written } => [Of(indexer, indexer.Setter, written.Receiver.Type)],
            CompoundAssignmentExpression { Target: IndexExpression { Indexer: { } indexer } written } => [Of(indexer, indexer.Setter, written.Receiver.Type)],
            MemberAccessExpression { Member: { } member } access => Of(member, access.Receiver.Type),
            InvocationExpression { Method: { } method, Receiver: MemberAccessExpression access } => [Of(method, access.Receiver.Type)],
            FunctionReferenceExpression { Method: var method, Receiver: { } bound } => [Of(method, bound.Type)],
            IndexExpression { Indexer: { } indexer } index => [Of(indexer, indexer.Getter, index.Receiver.Type)],
            NewExpression creation => [
                .. creation.Constructor is { } constructor ? [new Use(constructor, constructor.DeclaringType, creation.Type, constructor.Modifiers.Accessibility)] : (IEnumerable<Use>)[],
                .. creation.Initializer.SelectMany(entry => entry.Member is PropertyResult { Property: var property } ? [Of(property, property.Setter, creation.Type)]
                    : entry.Member is { } member ? Of(member, creation.Type) : [])],
            PropertyPattern pattern => pattern.Subpatterns.SelectMany(subpattern => subpattern.Member is { } member ? Of(member, pattern.NarrowedType) : []),
            _ => [],
        };
    }

    private static IEnumerable<Use> Of(LookupResult member, IMistType receiver)
    {
        return member switch
        {
            FieldResult { Field: var field } => [new Use(field, field.DeclaringType, receiver, field.Modifiers.Accessibility)],
            PropertyResult { Property: var property } => [Of(property, property.Getter, receiver)],
            _ => [],
        };
    }

    private static Use Of(Method method, IMistType receiver)
    {
        return new Use(method, method.DeclaringType, receiver, method.Modifiers.Accessibility);
    }

    private static Use Of(Property property, PropertyAccessor? accessor, IMistType receiver)
    {
        return new Use(property, property.DeclaringType, receiver, property.Modifiers.Accessibility, accessor?.Accessibility ?? Accessibility.Public);
    }

    private static Use Of(Indexer indexer, PropertyAccessor? accessor, IMistType receiver)
    {
        return new Use(indexer, indexer.DeclaringType, receiver, indexer.Modifiers.Accessibility, accessor?.Accessibility ?? Accessibility.Public);
    }

    private sealed record Use(object Member, MemberType? Declaring, IMistType Receiver, params Accessibility[] Levels);
}