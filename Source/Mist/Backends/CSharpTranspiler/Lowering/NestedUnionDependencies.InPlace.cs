using Mist.ProgramAnalysis;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// A copy that stays in its declaration's place is closed by types written elsewhere, so it may name one its own
/// place cannot reach. Every generated file is one assembly, so such a type is granted assembly access.
/// </summary>
internal sealed partial class NestedUnionDependencies
{
    private IEnumerable<IMistType> BeyondReach(
        IReadOnlyCollection<ConstructedType> instances, Lazy<ILookup<MistType?, SourceRoot>> bodies)
    {
        foreach(var instance in instances.Where(instance => instance.TypeArguments.Any(IsRestricted)))
        {
            var places = Places(instance).ToList();
            foreach(var type in Written(instance, bodies.Value).SelectMany(Named).Where(type => !Reaches(places, type)))
            {
                yield return type;
            }
        }
    }

    private IEnumerable<IMistType> Places(IMistType? innermost)
    {
        for(var place = innermost; place is not null;)
        {
            yield return place;
            var instance = place as ConstructedType;
            place = instance is not null && Specialized(instance) is not null && (Placement(instance) ?? NestedUnionPlacement.ForPayload(instance)) is { } placement
                ? (IMistType?)placement.Construction ?? placement.Owner
                : (IMistType?)instance?.Enclosing ?? (Definition(place) as MistType)?.DeclaringType;
        }
    }

    private bool IsRestricted(IMistType type)
    {
        return Named(type).Any(named => EmittedSite(named) is { Access: Accessibility.Private or Accessibility.Protected });
    }

    private bool Reaches(IEnumerable<IMistType> places, IMistType type)
    {
        return EmittedSite(type) is not { Access: Accessibility.Private or Accessibility.Protected } site
            || places.Any(place => site.IsOwnedBy(Definition(place) as MemberType, place as ConstructedType) || site.IsInheritedBy(place));
    }
}