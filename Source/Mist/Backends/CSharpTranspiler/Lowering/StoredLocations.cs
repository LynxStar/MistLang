using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// Where a carrier keeps the value a pattern narrows to, spelled from the carrier's own location. Both spellings
/// throw when the carrier holds something else, so a use the tag test does not dominate cannot reach another member.
/// A union keeps a struct member in a box that every C# copy of the carrier shares, which is what lets a lent or
/// moved carrier show the write; <see cref="DerivedCloneEmitter"/> gives a Mist copy a box of its own.
/// </summary>
internal static class StoredLocations
{
    public static string? Of(string carrier, IMistType source, IMistType bound)
    {
        if(BodyEmitter.SameLocationType(source, bound))
        {
            return carrier;
        }

        var held = Requirement.Unrefined(TypeNameEmitter.Closed(source));
        if(OptionalUnion.InnerType(held) is { } payload)
        {
            return TypeNameEmitter.IsValueKind(payload) && BodyEmitter.SameLocationType(payload, bound)
                ? $"MistOwnership.PresentPayload(ref {carrier})[0]"
                : null;
        }

        return held is UnionType union && Member(union, bound) is { } member
            ? $"{carrier}.{UnionCarrierNames.StoredAccessor(member, union)}"
            : null;
    }

    public static bool InCarrier(IMistType constituent)
    {
        return constituent is not TypeParameter && TypeNameEmitter.IsValueKind(constituent) && LendingConvention.Located(constituent);
    }

    public static bool SharedByCopy(IMistType type)
    {
        return SharedByCopy(type, []);
    }

    private static bool SharedByCopy(IMistType type, HashSet<StructType> visiting)
    {
        type = Requirement.Unrefined(TypeNameEmitter.Closed(type));
        return (type is ConstructedType constructed ? constructed.Definition : type) switch
        {
            TypeAlias { AliasedType: { } aliased } => SharedByCopy(aliased, visiting),
            UnionType union => union.Constituents.Any(constituent => (!OptionalUnion.IsOptional(union) && InCarrier(constituent)) || SharedByCopy(constituent, visiting)),
            ITupleType tuple => tuple.ElementTypes.Any(element => SharedByCopy(element, visiting)),
            StructType held when visiting.Add(held) => InstanceStorage.Of(held).Any(slot => SharedByCopy(slot.Type, visiting)),
            _ => false,
        };
    }

    private static IMistType? Member(UnionType union, IMistType bound)
    {
        var members = union.Constituents.Where(constituent => InCarrier(constituent) && BodyEmitter.SameLocationType(constituent, bound)).ToArray();
        return members.Length == 1 ? members[0] : null;
    }
}