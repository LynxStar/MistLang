using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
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
        var entries = new Lazy<List<IMistType>>(() => [.. classes.Where(type => type.BaseType is { } parent && IsAmbient(parent))
            .SelectMany(type => UnionSpecialization.Specializes(type) ? UnionSpecialization.InstancesOf(type) : (IEnumerable<IMistType>)[type])]);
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
            site = site is null ? null : site with { IsAssemblyOnly = IsAssemblyOnly(site, named) };
            carriers[name] = new Carrier(name, union, site)
            {
                IsInherited = site is not null && IsAmbient(site.Owner),
                Spelled = [.. carriers.GetValueOrDefault(name)?.Spelled ?? [], union],
            };
        }

        placed = [.. carriers.Values.SelectMany(carrier => carrier.IsInherited ? Inherited(carrier, entries.Value) : [carrier])];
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

    private static IEnumerable<Carrier> Inherited(Carrier carrier, List<IMistType> entries)
    {
        var restrictions = CarrierVisibility.Restrictions(carrier.Union, emitted: true).Where(restriction => !restriction.AssemblyAccess).ToList();
        var holders = entries.Where(type => restrictions.TrueForAll(restriction => Inside(type).CanName(restriction, restriction.Access))).ToList();
        foreach(var type in holders.Where(type => !holders.Exists(outer => IsConfined(type, outer))))
        {
            var (access, isAssemblyOnly) = UnionSpecialization.InheritedAccess(carrier.Union, type);
            yield return carrier with { Site = Inside(type) with { Access = access, IsAssemblyOnly = isAssemblyOnly } };
        }
    }

    private static CarrierVisibility.Site Inside(IMistType type)
    {
        var construction = type as ConstructedType;
        return new((MemberType)(construction?.Definition ?? type), construction, Accessibility.Protected);
    }

    private static bool IsConfined(IMistType type, IMistType outer)
    {
        if(type is ConstructedType instance && NestedUnionPlacement.For(instance) is not null)
        {
            return false;
        }

        var isPrivate = false;
        var container = Inside(outer).Owner;
        for(MistType? current = Inside(type).Owner; current is not null && !ReferenceEquals(current, container); current = current.DeclaringType)
        {
            isPrivate |= Declarations.ModifiersOf(current)?.Accessibility == Accessibility.Private;
            if(ReferenceEquals(current.DeclaringType, container))
            {
                return isPrivate;
            }
        }

        return false;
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
            && plan.carriers.GetValueOrDefault(UnionCarrierNames.CarrierName(wide)) is { } destination && source.Name != destination.Name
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
        // Nothing can be declared in a .NET class, so each Mist class that derives from one directly holds the carriers of
        // its protected types. Unrelated classes hold their own, and only the simple name finds the one in reach.
        public bool IsInherited { get; init; }

        public IReadOnlyList<UnionType> Spelled { get; init; } = [Union];

        public string Reference()
        {
            return Site is null ? TypeNames.Of("", Name) : IsInherited ? Name : $"{TypeNameEmitter.Emit((IMistType?)Site.Construction ?? Site.Owner)}.{Name}";
        }

        public Accessibility Access()
        {
            if(Site is null)
            {
                return CarrierVisibility.IsPublic(Union) ? Accessibility.Public : Accessibility.Internal;
            }

            if(IsInherited)
            {
                return Site.Access;
            }

            var protectedDomain = Declarations.Narrowest(Accessibility.Protected, Declarations.Effective(Site.Owner));
            return Site.Access == Accessibility.Protected && Declarations.Effective(Union) == protectedDomain
                ? Accessibility.Protected : Accessibility.Private;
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