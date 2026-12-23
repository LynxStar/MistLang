using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The last step of a plan, once every copy has its place. A copy that exposes protected types of two owners, or one inside a declaration
/// that another copy widened, agrees with C# in no single place: C# compares a protected type only with the declaration directly around
/// each protected level. The types it exposes are granted assembly access, and a copy reachable beyond the assembly is kept inside it.
/// </summary>
internal sealed partial class NestedUnionDependencies
{
    private readonly HashSet<(IMistType Definition, string Name)> assemblyOnly = [];

    public bool IsAssemblyOnly(IMistType type)
    {
        return assemblyOnly.Count != 0 && assemblyOnly.Contains(Key(type));
    }

    public void CoverExposures(IReadOnlyCollection<ConstructedType> instances)
    {
        var restricted = instances.Where(NamesRestricted).ToList();
        var widened = new Queue<IMistType>();
        do
        {
            Widen(widened);
            foreach(var instance in restricted)
            {
                foreach(var type in Uncovered(instance).ToList())
                {
                    Grant(type, widened);
                    if(!IsWithinAssembly(instance))
                    {
                        _ = assemblyOnly.Add(Key(instance));
                    }
                }
            }
        }
        while(widened.Count > 0);
    }

    private IEnumerable<IMistType> Uncovered(ConstructedType instance)
    {
        var places = Places(instance).ToList();
        foreach(var site in CarrierVisibility.Restrictions(instance).DistinctBy(site => (site.Owner, site.Specialization, site.Access)))
        {
            var exposed = new Lazy<List<IMistType>>(() => [.. NestedUnionPlacement.Exposed(instance, site).SelectMany(Named)]);
            foreach(var type in Named(instance).Where(type => Matches(type, site) && !IsCovered(type, places) && exposed.Value.Exists(other => Key(other) == Key(type))))
            {
                yield return type;
            }
        }
    }

    private bool Matches(IMistType type, CarrierVisibility.Site site)
    {
        return EmittedSite(type) is { } own && own.Access == site.Access && own.IsOwnedBy(site.Owner, site.Construction)
            && Definition(type) is not DeclaredType { Assembly.Kind: MistAssemblyKind.Ambient };
    }

    private bool IsCovered(IMistType type, List<IMistType> places)
    {
        return Admits(type, Accessibility.Public, places)
            || (GrantsAssemblyAccess(type) && places.Exists(place => IsAssemblyOnly(place) && UngrantedAccess(place) == Accessibility.Protected));
    }
}