using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// Where a carrier keeps the value a pattern narrows to, spelled from the carrier's own location. Both spellings
/// throw when the carrier holds something else, so a use the tag test does not dominate cannot reach another member.
/// An owning union shares its box with a lend or move until a clone gives it a new box. An ordinary union
/// copies by assignment, so its mutable payload must live inside the carrier itself.
/// </summary>
internal static class StoredLocations
{
    public static string? Of(string carrier, IMistType source, IMistType bound, bool narrowed = false)
    {
        if(BodyEmitter.SameLocationType(source, bound))
        {
            return carrier;
        }

        var held = Requirement.Unrefined(TypeNameEmitter.Closed(source));
        if(held is TypeParameter && LendingConvention.Located(held) && InCarrier(bound))
        {
            var open = TypeNameEmitter.Emit(held);
            var matched = TypeNameEmitter.Emit(bound);
            var access = TypeNames.Of("System.Runtime.CompilerServices.Unsafe");
            return $"(typeof({open}) == typeof({matched}) ? ref {access}.As<{open}, {matched}>(ref {carrier}) : ref {access}.Unbox<{matched}>((object){carrier}!))";
        }

        if(OptionalUnion.InnerType(held) is { } payload)
        {
            if(!TypeNameEmitter.IsValueKind(payload) || !BodyEmitter.SameLocationType(payload, bound))
            {
                return null;
            }

            return narrowed
                ? $"{TypeNames.Of("MistOwnership")}.NarrowedPayload(in {carrier})"
                : $"{TypeNames.Of("MistOwnership")}.PresentPayload(ref {carrier})[0]";
        }

        return held is UnionType union && Member(union, bound) is { } member
            ? $"{carrier}.{UnionCarrierNames.StoredAccessor(member, union)}"
            : null;
    }

    public static IMistType Carrier(Expression location)
    {
        return location is LocalReferenceExpression { IsNarrowed: true } narrowed ? narrowed.Local.Type : location.Type;
    }

    public static bool InCarrier(IMistType constituent)
    {
        return constituent is not TypeParameter && TypeNameEmitter.IsValueKind(constituent) && LendingConvention.Located(constituent);
    }

    public static bool StoresInline(UnionType union)
    {
        return union.Constituents.Any(InCarrier) && !OwnedTypes.IsOwnedValue(union, CloneDemand.Clones ?? FlowGraphs.Shared.Clones);
    }

    public static bool SharedByCopy(IMistType type)
    {
        return SharedByCopy(type, []);
    }

    private static bool SharedByCopy(IMistType type, HashSet<StructType> visiting)
    {
        type = Requirement.Unrefined(TypeNameEmitter.Closed(type));
        var closed = type as ConstructedType;
        var substitution = TypeSubstitution.ForReceiver(closed);

        switch(closed?.Definition ?? type)
        {
            case TypeAlias { AliasedType: { } aliased }:
                return SharedByCopy(substitution.Apply(aliased, interner: null), visiting);

            case UnionType union:
                var boxed = !OptionalUnion.IsOptional(union) && !StoresInline(union);
                return union.Constituents.Any(constituent => (boxed && InCarrier(constituent)) || SharedByCopy(constituent, visiting));

            case ITupleType tuple:
                return tuple.ElementTypes.Any(element => SharedByCopy(element, visiting));

            case StructType held when visiting.Add(held):
                try
                {
                    return InstanceStorage.Of(held).Any(slot => SharedByCopy(substitution.Apply(slot.Type, interner: null), visiting));
                }
                finally
                {
                    _ = visiting.Remove(held);
                }

            case StructType:
                return Closing(closed).Any(argument => SharedByCopy(argument, visiting));

            default:
                return false;
        }
    }

    private static IEnumerable<IMistType> Closing(ConstructedType? closed)
    {
        return closed is null ? [] : [.. closed.TypeArguments, .. Closing(closed.Enclosing)];
    }

    private static IMistType? Member(UnionType union, IMistType bound)
    {
        var members = UnionStorage.Members(union).Select(entry => entry.Member)
            .Where(constituent => InCarrier(constituent) && BodyEmitter.SameLocationType(constituent, bound)).ToArray();
        return members.Length == 1 ? members[0] : null;
    }
}