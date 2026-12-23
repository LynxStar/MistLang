using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

/// <summary>
/// Whether two types that share a name hold different declarations at the same position. A structural
/// type is named by its parts' short names, so <c>(A.C, int)</c> and <c>(B.C, int)</c> are named alike.
/// </summary>
internal static class DistinctDeclarations
{
    public static bool Among(IMistType left, IMistType right)
    {
        if(ReferenceEquals(left, right))
        {
            return false;
        }

        return (left, right) switch
        {
            (TypeAlias { AliasedType: { } target }, _) => Among(target, right),
            (_, TypeAlias { AliasedType: { } target }) => Among(left, target),
            (TypeAlias, _) or (_, TypeAlias) => false,
            (INamedTupleType named, _) => Among(named.Underlying, right),
            (_, INamedTupleType named) => Among(left, named.Underlying),
            (ConstructedType first, ConstructedType second) => Among(first.Definition, second.Definition)
                || AmongAny(first.TypeArguments, second.TypeArguments)
                || (first.Enclosing is { } outer && second.Enclosing is { } other && Among(outer, other)),
            (ITupleType first, ITupleType second) => AmongAny(first.ElementTypes, second.ElementTypes),
            (FunctionType first, FunctionType second) => Among(first.ReturnType, second.ReturnType)
                || AmongAny(first.ParameterTypes, second.ParameterTypes),
            (UnionType first, UnionType second) => !HoldsEach(first, second) || !HoldsEach(second, first),
            (RefinedType first, RefinedType second) => first.SlotsApartFrom(second).Any(apart => apart is { Argument: LiftedType, Slot: LiftedType }),
            (DeclaredType first, DeclaredType second) => !NamesOneType(first, second),
            _ => false,
        };
    }

    public static bool NamesOneType(DeclaredType left, DeclaredType right)
    {
        return string.Equals(left.FullyQualifiedName, right.FullyQualifiedName, StringComparison.Ordinal)
            || (left.ClrMetadataName is { } runtime && string.Equals(runtime, right.ClrMetadataName, StringComparison.Ordinal));
    }

    private static bool HoldsEach(UnionType holder, UnionType held)
    {
        return held.Constituents.All(constituent => holder.Constituents.Any(candidate =>
            string.Equals(candidate.Name, constituent.Name, StringComparison.Ordinal) && !Among(candidate, constituent)));
    }

    private static bool AmongAny(IReadOnlyList<IMistType> left, IReadOnlyList<IMistType> right)
    {
        return left.Zip(right).Any(pair => Among(pair.First, pair.Second));
    }
}