using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal sealed class UnionCarriers
{
    [ThreadStatic]
    private static UnionCarriers? active;

    private readonly SortedDictionary<string, Carrier> carriers = new(StringComparer.Ordinal);
    private readonly List<Carrier> placed;
    private readonly ILookup<MemberType?, Carrier> byOwner;

    private UnionCarriers(IEnumerable<UnionType> unions, IEnumerable<ClassType> classes)
    {
        var hierarchy = new Lazy<List<ClassType>>(() => [.. classes.Where(type => type.BaseType is not null)]);
        foreach(var union in unions)
        {
            var name = UnionCarrierNames.CarrierName(union);
            var named = CarrierVisibility.Restrictions(union, emitted: true).ToList();
            var restrictions = named
                .Where(site => site is not { Access: Accessibility.Private, AssemblyAccess: true }).OrderByDescending(site => Depth(site.Owner))
                .ThenByDescending(site => site.Access == Accessibility.Private).ToList();
            var scopeRestrictions = restrictions.Where(restriction => !restriction.AssemblyAccess).ToList();
            var candidates = scopeRestrictions.Count == 0 ? restrictions : scopeRestrictions;
            var site = candidates.FirstOrDefault(candidate =>
                scopeRestrictions.All(restriction => candidate.CanName(restriction, restriction.Access)))
                ?? candidates.Find(candidate => IsAmbient(candidate.Owner)) ?? candidates.FirstOrDefault();
            if(site is { Access: Accessibility.Protected } && !IsAmbient(site.Owner))
            {
                var (access, isAssemblyOnly) = UnionSpecialization.InheritedAccess(union, (IMistType?)site.Construction ?? site.Owner);
                site = site with { Access = access, IsAssemblyOnly = access == Accessibility.Protected && (isAssemblyOnly || IsAssemblyOnly(site, named)) };
            }

            carriers[name] = new Carrier(name, union, site)
            {
                IsInherited = site is not null && IsAmbient(site.Owner),
                Spelled = [.. carriers.GetValueOrDefault(name)?.Spelled ?? [], union],
            };
        }

        placed = [.. carriers.Values.SelectMany(carrier => carrier.IsInherited ? Inherited(carrier, hierarchy.Value) : [carrier])];
        byOwner = placed.ToLookup(carrier => carrier.Site?.Owner);
    }

    public static IDisposable Enter(IEnumerable<UnionType> unions, IEnumerable<ClassType>? classes = null)
    {
        var previous = active;
        active = new UnionCarriers(unions, classes ?? []);
        return new Scope(previous);
    }

    private static bool IsAssemblyOnly(CarrierVisibility.Site site, List<CarrierVisibility.Site> named)
    {
        var owner = (IMistType?)site.Construction ?? site.Owner;
        return site.Access == Accessibility.Protected && Declarations.Effective(owner) is Accessibility.Public or Accessibility.Protected
            && named.Exists(other => other.IsAssemblyOnly || (other is { Access: Accessibility.Protected, AssemblyAccess: true }
                && !other.IsOwnedBy(site.Owner, site.Construction) && !other.IsInheritedBy(owner)));
    }

    private static bool IsAmbient(IMistType type)
    {
        return (type is ConstructedType constructed ? constructed.Definition : type) is DeclaredType { Assembly.Kind: MistAssemblyKind.Ambient };
    }

    private static IEnumerable<Carrier> Inherited(Carrier carrier, List<ClassType> hierarchy)
    {
        var restrictions = CarrierVisibility.Restrictions(carrier.Union, emitted: true).Where(restriction => !restriction.AssemblyAccess).ToList();
        var holders = hierarchy.Where(type => IsAmbient(type.BaseType!)).SelectMany(Closings).Where(isAble).ToList();
        var shared = holders.Select(type => (Type: type, Outer: holders.Find(outer => Shares(type, outer, carrier, hierarchy)))).ToList();
        var leaving = shared.Where(entry => entry.Outer is not null).SelectMany(entry => Leaving(entry.Type, entry.Outer!, hierarchy)).Distinct().SelectMany(Closings).Where(isAble);
        foreach(var type in shared.Where(entry => entry.Outer is null).Select(entry => entry.Type).Concat(leaving))
        {
            var (access, isAssemblyOnly) = UnionSpecialization.InheritedAccess(carrier.Union, type);
            yield return carrier with { Site = Inside(type) with { Access = access, IsAssemblyOnly = isAssemblyOnly } };
        }

        bool isAble(IMistType type)
        {
            return restrictions.TrueForAll(restriction => Inside(type).CanName(restriction, restriction.Access));
        }
    }

    /// <summary>
    /// Whether a class nested in another holder names the carrier only where that holder's own is in reach. A class outside
    /// that derives from it (<see cref="Leaving"/>) then sees no member of the carrier's type and holds its own.
    /// </summary>
    private static bool Shares(IMistType type, IMistType outer, Carrier carrier, List<ClassType> hierarchy)
    {
        var (nested, container) = (Inside(type).Owner, Inside(outer).Owner);
        return !ReferenceEquals(nested, container) && IsWithin(nested, container) && (type is not ConstructedType instance || NestedUnionPlacement.For(instance) is null)
            && hierarchy.Where(member => UnsafeReach.DerivesFrom(member, nested) && IsWithin(member, container)).SelectMany(Closings)
                .All(member => isSheltered(member) || Naming(member, NestedUnionPlacement.SignatureTypes(Inside(member).Owner, exposedOnly: true), carrier) == 0
                    || IsPrivatelyExposed(member, carrier, hierarchy));

        bool isSheltered(IMistType member)
        {
            var owner = Inside(member).Owner;
            return Enclosing(owner).Prepend(owner).TakeWhile(current => !ReferenceEquals(current, container))
                .Any(current => Declarations.ModifiersOf(current)?.Accessibility is Accessibility.Private or Accessibility.Protected);
        }
    }

    /// <summary>
    /// The level C# takes in place of <c>protected</c> for a member typed by a carrier that is less visible than the member, or
    /// null. A carrier confined to the assembly takes a member that is too, and one held by a class around the member's own takes
    /// only a private member, which is enough where no other class derives from the member's (<see cref="IsPrivatelyExposed"/>).
    /// </summary>
    public static string? Narrowed(object member, MemberType owner)
    {
        if(active is not { } plan || !plan.placed.Exists(carrier => carrier.Site is { Access: Accessibility.Protected, AssemblyAccess: false }) || NativeSlotFills.Fills(member))
        {
            return null;
        }

        var places = Around(UnionSpecialization.Place(owner)).ToList();
        var sites = NestedUnionDependencies.Written(member).Select(TypeNameEmitter.Closed).SelectMany(NestedUnionDependencies.Unions)
            .Select(UnionCarrierNames.CarrierName).Distinct(StringComparer.Ordinal).Select(name => plan.InReach(name, places))
            .OfType<CarrierVisibility.Site>().Where(site => site is { Access: Accessibility.Protected, AssemblyAccess: false } && !IsSheltered(site, places)).ToList();
        return sites.Exists(site => !IsHeldBy(places[0], site)) ? "private "
            : sites.Exists(site => site.IsAssemblyOnly) ? "private protected " : null;
    }

    private CarrierVisibility.Site? InReach(string name, List<IMistType> places)
    {
        var named = placed.FindAll(carrier => carrier.Name == name && carrier.Site is not null);
        return places.Select(place => named.Find(carrier => IsHeldBy(place, carrier.Site!))?.Site).FirstOrDefault(site => site is not null);
    }

    private static bool IsHeldBy(IMistType place, CarrierVisibility.Site site)
    {
        return site.IsOwnedBy(Inside(place).Owner, place as ConstructedType) || site.IsInheritedBy(place);
    }

    private static bool IsSheltered(CarrierVisibility.Site site, List<IMistType> places)
    {
        return places.Where((place, i) => !UnionSpecialization.GrantsAssemblyAccess(place) && Inside(place).Owner.Modifiers.Accessibility switch
        {
            Accessibility.Private => places.Skip(i + 1).Any(outer => IsHeldBy(outer, site)),
            Accessibility.Protected => !site.IsAssemblyOnly && places.Skip(i + 1).Take(1).Any(outer => IsHeldBy(outer, site)),
            _ => false,
        }).Any();
    }

    private static IEnumerable<IMistType> Around(IMistType innermost)
    {
        for(var place = innermost; place is not null; place = (IMistType?)(place as ConstructedType)?.Enclosing ?? Inside(place).Owner.DeclaringType)
        {
            yield return place;
        }
    }

    private static bool IsPrivatelyExposed(IMistType type, Carrier carrier, List<ClassType> hierarchy)
    {
        var owner = (ClassType)Inside(type).Owner;
        return !IsDerivedFrom(owner, hierarchy)
            && Naming(type, ProtectedTypes(owner, hierarchy), carrier) == Naming(type, NestedUnionPlacement.SignatureTypes(owner, exposedOnly: true), carrier);
    }

    private static bool IsDerivedFrom(ClassType owner, List<ClassType> hierarchy)
    {
        return hierarchy.Exists(member => !ReferenceEquals(member, owner) && UnsafeReach.DerivesFrom(member, owner));
    }

    private static IEnumerable<IMistType> ProtectedTypes(ClassType owner, List<ClassType> hierarchy)
    {
        IEnumerable<object> members = [.. owner.EnumerateDelegates().Where(method => isProtected(method.Modifiers)), .. owner.PropertiesList.Where(property => isProtected(property.Modifiers)),
            .. owner.IndexersList.Where(indexer => isProtected(indexer.Modifiers)), .. owner.FieldsList.Where(field => isProtected(field.Modifiers))];
        return members.SelectMany(NestedUnionDependencies.Written).Concat(owner.NestedTypes.OfType<ClassType>()
            .Where(nested => nested.Modifiers.Accessibility != Accessibility.Private && !IsDerivedFrom(nested, hierarchy)).SelectMany(nested => ProtectedTypes(nested, hierarchy)));

        static bool isProtected(MemberModifiers modifiers)
        {
            return modifiers.Accessibility == Accessibility.Protected;
        }
    }

    private static int Naming(IMistType type, IEnumerable<IMistType> signature, Carrier carrier)
    {
        var closing = TypeSubstitution.ForReceiver(type as ConstructedType);
        return signature.Select(named => closing.Apply(named, interner: null)).SelectMany(NestedUnionDependencies.Unions).Count(union => UnionCarrierNames.CarrierName(union) == carrier.Name);
    }

    private static IEnumerable<ClassType> Leaving(IMistType type, IMistType outer, List<ClassType> hierarchy)
    {
        var (nested, container) = (Inside(type).Owner, Inside(outer).Owner);
        return hierarchy.Where(member => UnsafeReach.DerivesFrom(member, nested) && !IsWithin(member, container)
            && Inside(member.BaseType!).Owner is var parent && IsWithin(parent, container)
            && !Enclosing(member).Any(enclosing => UnsafeReach.DerivesFrom(enclosing, container)));
    }

    private static IEnumerable<IMistType> Closings(ClassType type)
    {
        return UnionSpecialization.Specializes(type) ? UnionSpecialization.InstancesOf(type) : [type];
    }

    private static bool IsWithin(MistType type, MistType container)
    {
        return ReferenceEquals(type, container) || Enclosing(type).Contains(container);
    }

    private static IEnumerable<MistType> Enclosing(MistType type)
    {
        for(var current = type.DeclaringType; current is not null; current = current.DeclaringType)
        {
            yield return current;
        }
    }

    private static CarrierVisibility.Site Inside(IMistType type)
    {
        var construction = type as ConstructedType;
        return new((MemberType)(construction?.Definition ?? type), construction, Accessibility.Protected);
    }

    public static string Reference(UnionType union)
    {
        var name = UnionCarrierNames.CarrierName(union);
        return active?.carriers.GetValueOrDefault(name) is { } carrier
            ? carrier.Reference()
            : TypeNames.Of("", name);
    }

    public static (string Opening, string Closing)? Entering(IMistType? from, IMistType? slot)
    {
        return active is { } plan && from is not null && slot is not null
            && UnknownUnions.Carrier(from) is { } narrow && UnknownUnions.Carrier(slot) is { } wide
            && plan.carriers.GetValueOrDefault(UnionCarrierNames.CarrierName(narrow)) is { } source
            && plan.carriers.GetValueOrDefault(UnionCarrierNames.CarrierName(wide)) is { } destination
                ? UnionCarrierEmitter.Entering(narrow, source, wide, destination)
                : null;
    }

    public static void EmitGlobal(CSharpWriter writer)
    {
        if(active is not { } plan)
        {
            return;
        }

        var anyEmitted = false;
        foreach(var carrier in plan.byOwner[null])
        {
            TypeEmitter.SeparateMember(writer, ref anyEmitted);
            UnionCarrierEmitter.Emit(carrier, plan.byOwner[null], writer);
        }
    }

    public static void EmitNested(MemberType owner, CSharpWriter writer, ref bool anyEmitted)
    {
        if(active is not { } plan)
        {
            return;
        }

        // One Mist owner can have several C# declarations with distinct private scopes.
        var current = UnionSpecialization.SpecializationPath(UnionSpecialization.Current());
        foreach(var carrier in plan.byOwner[owner])
        {
            if(carrier.Site!.Specialization != current)
            {
                continue;
            }

            TypeEmitter.SeparateMember(writer, ref anyEmitted);
            UnionCarrierEmitter.Emit(carrier, plan.VisibleFrom(carrier.Site), writer);
        }
    }

    private IEnumerable<Carrier> VisibleFrom(CarrierVisibility.Site site)
    {
        foreach(var carrier in placed)
        {
            if(carrier.Site is null || site.CanName(carrier.Site, carrier.Access()))
            {
                yield return carrier;
            }
        }
    }

    private static int Depth(MemberType type)
    {
        var depth = 0;
        for(var current = type.DeclaringType; current is not null; current = current.DeclaringType)
        {
            depth++;
        }

        return depth;
    }

    internal sealed record Carrier(string Name, UnionType Union, CarrierVisibility.Site? Site)
    {
        // Nothing can be declared in a .NET class, so the Mist classes that derive from one hold the carriers of its protected
        // types, as Inherited places them. Unrelated classes hold their own, and only the simple name finds the one in reach.
        public bool IsInherited { get; init; }

        public IReadOnlyList<UnionType> Spelled { get; init; } = [Union];

        public string Reference()
        {
            return Site is null ? TypeNames.Of("", Name) : IsInherited ? Name : $"{TypeNameEmitter.Emit((IMistType?)Site.Construction ?? Site.Owner)}.{Name}";
        }

        public Accessibility Access()
        {
            return Site?.Access ?? (CarrierVisibility.IsPublic(Union) ? Accessibility.Public : Accessibility.Internal);
        }
    }

    private sealed class Scope(UnionCarriers? previous) : IDisposable
    {
        public void Dispose()
        {
            active = previous;
        }
    }
}