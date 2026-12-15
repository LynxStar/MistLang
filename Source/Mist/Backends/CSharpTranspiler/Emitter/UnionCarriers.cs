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
            var site = Restrictions(union).OrderByDescending(site => Depth(site.Owner))
                .ThenByDescending(site => site.Access == Accessibility.Private).FirstOrDefault();
            carriers[name] = new Carrier(name, union, site);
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

    private IEnumerable<Carrier> VisibleFrom(Site site)
    {
        foreach(var carrier in carriers.Values)
        {
            if(carrier.Site is null || site.CanName(carrier.Site))
            {
                yield return carrier;
            }
        }
    }

    private static IEnumerable<Site> Restrictions(IMistType type)
    {
        type = BodyEmitter.Unaliased(type);
        var construction = type as ConstructedType;
        var definition = construction?.Definition ?? type;

        if(definition is DeclaredType { DeclaringType: MemberType owner }
            && Declarations.ModifiersOf(definition)?.Accessibility is (Accessibility.Private or Accessibility.Protected) and var access)
        {
            yield return new Site(owner, construction?.Enclosing, access);
        }

        if(definition is DeclaredType { DeclaringType: MemberType declaring })
        {
            foreach(var restriction in Restrictions((IMistType?)construction?.Enclosing ?? declaring))
            {
                yield return restriction;
            }
        }

        var parts = type switch
        {
            ConstructedType constructed => constructed.TypeArguments.Where((_, ordinal) => SlotRoutes.ValueRoutedSlot(definition, ordinal) is null),
            LiftedType { Value: TypePackValue pack } => pack.Elements,
            SpreadType spread => [spread.Operand],
            _ => Declarations.Parts(type),
        };
        foreach(var part in parts)
        {
            foreach(var restriction in Restrictions(part))
            {
                yield return restriction;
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

    internal sealed record Site(MemberType Owner, ConstructedType? Construction, Accessibility Access)
    {
        public string Specialization => UnionSpecialization.SpecializationPath(Construction);

        public bool CanName(Site other)
        {
            for(var current = (IMistType?)Construction ?? Owner; current is not null;)
            {
                var enclosing = current as ConstructedType;
                var definition = (enclosing?.Definition ?? current) as MemberType;
                if(ReferenceEquals(definition, other.Owner) && UnionSpecialization.SpecializationPath(enclosing) == other.Specialization)
                {
                    return true;
                }

                current = (IMistType?)enclosing?.Enclosing ?? definition?.DeclaringType;
            }

            return false;
        }
    }

    internal sealed record Carrier(string Name, UnionType Union, Site? Site)
    {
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