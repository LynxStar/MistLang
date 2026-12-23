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
    private readonly ILookup<MemberType?, Carrier> byOwner;

    private UnionCarriers(IEnumerable<UnionType> unions)
    {
        foreach(var union in unions)
        {
            var name = UnionCarrierNames.CarrierName(union);
            var restrictions = CarrierVisibility.Restrictions(union, emitted: true)
                .Where(site => site is not { Access: Accessibility.Private, AssemblyAccess: true }).OrderByDescending(site => Depth(site.Owner))
                .ThenByDescending(site => site.Access == Accessibility.Private).ToList();
            var scopeRestrictions = restrictions.Where(restriction => !restriction.AssemblyAccess).ToList();
            var candidates = scopeRestrictions.Count == 0 ? restrictions : scopeRestrictions;
            var site = candidates.FirstOrDefault(candidate =>
                scopeRestrictions.All(restriction => candidate.CanName(restriction, restriction.Access))) ?? candidates.FirstOrDefault();
            carriers[name] = new Carrier(name, union, site) { Spelled = [.. carriers.GetValueOrDefault(name)?.Spelled ?? [], union] };
        }

        byOwner = carriers.Values.ToLookup(carrier => carrier.Site?.Owner);
    }

    public static IDisposable Enter(IEnumerable<UnionType> unions)
    {
        var previous = active;
        active = new UnionCarriers(unions);
        return new Scope(previous);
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
        foreach(var carrier in carriers.Values)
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
        public IReadOnlyList<UnionType> Spelled { get; init; } = [Union];

        public string Reference()
        {
            return Site is null ? TypeNames.Of("", Name) : $"{TypeNameEmitter.Emit((IMistType?)Site.Construction ?? Site.Owner)}.{Name}";
        }

        public Accessibility Access()
        {
            if(Site is null)
            {
                return CarrierVisibility.IsPublic(Union) ? Accessibility.Public : Accessibility.Internal;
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