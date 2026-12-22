using Mist.ProgramAnalysis;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// A copy moves beyond the place its leading restriction gives it only where C# would refuse it there. It would when the copy names a type
/// that nothing has widened, or when code outside the assembly can reach a declaration that names the copy or one of its restricted types.
/// Which types are widened depends on what has moved, so <see cref="NeededMoves"/> must be asked of the active plan before any further move.
/// </summary>
internal sealed partial class NestedUnionDependencies
{
    public bool MovesFurther(ConstructedType instance)
    {
        return moving.Contains(Key(instance));
    }

    public IReadOnlyCollection<ConstructedType> NeededMoves(ProgramModelClass model, IReadOnlyCollection<ConstructedType> instances)
    {
        var staying = instances.Where(CanMoveFurther).ToList();
        if(staying.Count == 0)
        {
            return [];
        }

        var moved = new List<ConstructedType>();
        var roots = SourceTypes.Of(model).OfType<MemberType>()
            .Where(type => type.DeclaringType is null && !UnionSpecialization.Specializes(type)).Cast<IMistType>().Concat(instances).ToList();
        while(true)
        {
            var exported = roots.Where(root => !IsWithinAssembly(root)).SelectMany(Exported).SelectMany(Named).Select(Key).ToHashSet();
            var needed = staying.Where(instance => IsRefusedInPlace(instance) || (exported.Contains(Key(instance)) && IsWithinAssembly(instance))).ToList();
            if(needed.Count == 0)
            {
                return moved;
            }

            var refused = needed.Select(Key).ToHashSet();
            _ = needed.RemoveAll(instance => Places(instance).Skip(1).Any(place => refused.Contains(Key(place))));
            moving.UnionWith(needed.Select(Key));
            moved.AddRange(needed);
            _ = staying.RemoveAll(needed.Contains);
        }
    }

    private NestedUnionPlacement? ForPayload(ConstructedType instance)
    {
        return NestedUnionPlacement.ForPayload(instance, MovesFurther(instance) ? NestedUnionPlacement.FurtherNames.Counted : NestedUnionPlacement.FurtherNames.Ignored);
    }

    private static bool CanMoveFurther(ConstructedType instance)
    {
        return NestedUnionPlacement.ForPayload(instance, NestedUnionPlacement.FurtherNames.Counted)
            != NestedUnionPlacement.ForPayload(instance, NestedUnionPlacement.FurtherNames.Ignored);
    }

    private bool IsRefusedInPlace(ConstructedType instance)
    {
        var refused = IsWithinAssembly(instance) ? NestedUnionPlacement.FurtherNames.RefusedInAssembly : NestedUnionPlacement.FurtherNames.RefusedBeyondAssembly;
        return NestedUnionPlacement.ForPayload(instance, refused, restriction => IsConfined(instance, restriction))
            != NestedUnionPlacement.ForPayload(instance, NestedUnionPlacement.FurtherNames.Ignored);
    }

    private bool IsConfined(ConstructedType instance, CarrierVisibility.Site restriction)
    {
        foreach(var place in Places(instance))
        {
            if(EmittedSite(place) is not { } site)
            {
                return false;
            }

            var owned = site.IsOwnedBy(restriction.Owner, restriction.Construction);
            var access = EmittedAccess(place);
            if(access == Accessibility.Private
                || (access == Accessibility.Protected && restriction.Access == Accessibility.Protected
                    && (owned || restriction.IsInheritedBy((IMistType?)site.Construction ?? site.Owner))))
            {
                return true;
            }

            if(owned)
            {
                return false;
            }
        }

        return false;
    }

    private bool IsWithinAssembly(IMistType type)
    {
        var places = Places(type).ToList();
        return places.Index().Any(place => UngrantedAccess(place.Item) is Accessibility.Private or Accessibility.Internal
            || (UngrantedAccess(place.Item) == Accessibility.Protected && places.Skip(place.Index + 1).FirstOrDefault() is { } holder && Definition(holder) is StructType));
    }

    private static IEnumerable<IMistType> Exported(IMistType type)
    {
        var copy = new NestedUnionPlacement.EmittedCopy(type, Exported: true);
        return NestedUnionPlacement.SignatureTypes((MemberType)Definition(type), exposedOnly: true, copy)
            .Select(signature => copy.Substitution.Apply(signature, interner: null));
    }
}