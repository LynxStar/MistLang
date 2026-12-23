using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The last step of a plan, once every copy has its place. A copy that exposes protected types of two owners, or one inside a declaration
/// that another copy widened, agrees with C# in no single place: C# compares a protected type only with the declaration directly around
/// each protected level. The types it exposes are granted assembly access, and a copy reachable beyond the assembly is kept inside it.
/// So is a declared type whose base or constraint names a copy that C# confines to the assembly.
/// </summary>
internal sealed partial class NestedUnionDependencies
{
    private readonly HashSet<(IMistType Definition, string Name)> assemblyOnly = [];

    public bool IsAssemblyOnly(IMistType type)
    {
        return assemblyOnly.Count != 0 && assemblyOnly.Contains(Key(type));
    }

    public void CoverExposures(ProgramModelClass model, IReadOnlyCollection<ConstructedType> instances)
    {
        var restricted = instances.Where(NamesRestricted).ToList();
        var heirs = restricted.Count == 0 ? [] : SourceTypes.Of(model).OfType<MemberType>().Where(MemberAccessibility.IsWithinProtected).ToList();
        var widened = new Queue<IMistType>();
        bool isConfining;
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

            var refused = heirs.SelectMany(RefusedHeirs).ToList();
            isConfining = refused.Count > 0;
            foreach(var place in refused)
            {
                _ = assemblyOnly.Add(Key(place));
                Grant(place, widened);
            }
        }
        while(widened.Count > 0 || isConfining);
    }

    private IEnumerable<IMistType> RefusedHeirs(MemberType type)
    {
        var constraints = type.TypeParametersList.SelectMany(parameter => parameter.ConstraintsList).OfType<TypeConstraint>().Select(constraint => constraint.ConstraintType);
        IEnumerable<IMistType> bases = type is AbstractType ? type.BaseAbstractTypes : type is ClassType { BaseType: { } parent } ? [parent] : [];
        var named = bases.Concat(UnionSpecialization.Specializes(type) ? [] : constraints).ToList();
        return (named.Count == 0 ? [] : Sites(type))
            .Where(site => !IsAssemblyOnly(site.Places[0]) && CanWiden(site.Places[0])
                && named.Exists(each => Named(site.Receiver.Apply(each, interner: null)).Any(part => !Admits(part, Accessibility.Public, site.Places))))
            .Select(site => site.Places[0]);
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