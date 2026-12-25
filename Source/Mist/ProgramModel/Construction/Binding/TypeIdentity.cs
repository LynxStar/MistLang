using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal static class TypeIdentity
{
    public static bool HasQualification(IMistType type)
    {
        if(type is IQualifiedType)
        {
            return true;
        }

        if(type is not (TypeAlias or RefinedType or ConstructedType or ITupleType or UnionType or FunctionType
            or SpreadType or LiftedType { Value: TypePackValue }))
        {
            return false;
        }

        return HasQualification(type, new HashSet<IMistType>(ReferenceEqualityComparer.Instance));
    }

    private static bool HasQualification(IMistType type, HashSet<IMistType> visited)
    {
        if(!visited.Add(type))
        {
            return false;
        }

        return type switch
        {
            IQualifiedType => true,
            TypeAlias { AliasedType: { } target } => HasQualification(target, visited),
            RefinedType refined => HasQualification(refined.BaseType, visited),
            ConstructedType constructed => (constructed.Definition is TypeAlias && HasQualification(constructed.Definition, visited))
                || constructed.TypeArguments.Any(argument => HasQualification(argument, visited))
                || (constructed.Enclosing is { } enclosing && HasQualification(enclosing, visited)),
            ITupleType tuple => tuple.ElementTypes.Any(element => HasQualification(element, visited)),
            UnionType union => union.Constituents.Any(constituent => HasQualification(constituent, visited)),
            FunctionType function => HasQualification(function.ReturnType, visited)
                || function.ParameterTypes.Any(parameter => HasQualification(parameter, visited)),
            SpreadType spread => HasQualification(spread.Operand, visited),
            LiftedType { Value: TypePackValue pack } => pack.Elements.Any(element => HasQualification(element, visited)),
            _ => false,
        };
    }

    public static bool RequiresErasedQualification(IMistType source, IMistType target)
    {
        return (HasQualification(source) || HasQualification(target)) && !OptionalUnion.IsVoid(target)
            && !ConversionRelation.IsWithinAsItself(source, target)
            && !(source is UnionType union && union.Constituents.Any(part => Same(part, target)));
    }

    public static bool Same(IMistType left, IMistType right)
    {
        left = AsItsBodyNamesIt(left);
        right = AsItsBodyNamesIt(right);

        if(ReferenceEquals(left, right))
        {
            return true;
        }

        return (left, right) switch
        {
            (TypeAlias { AliasedType: { } target }, _) => Same(target, right),
            (_, TypeAlias { AliasedType: { } target }) => Same(left, target),
            (ConstructedType { Definition: TypeAlias { AliasedType: not null } } alias, _) => Same(AliasTransparency.Expand(alias, interner: null), right),
            (_, ConstructedType { Definition: TypeAlias { AliasedType: not null } } alias) => Same(left, AliasTransparency.Expand(alias, interner: null)),
            (IQualifiedType first, IQualifiedType second) => first.Ownership == second.Ownership && Same(first.ReferentType, second.ReferentType),
            (IQualifiedType, _) or (_, IQualifiedType) => false,
            (INamedTupleType named, _) => Same(named.Underlying, right),
            (_, INamedTupleType named) => Same(left, named.Underlying),
            (PackElementType first, PackElementType second) => ReferenceEquals(first.Pack, second.Pack) && first.Index == second.Index
                && SameAll(first.Projection?.ElementTypes ?? [], second.Projection?.ElementTypes ?? []),
            (TypeParameter first, TypeParameter second) => first.IsSameParameter(second),
            (TypeParameter, _) or (_, TypeParameter) => false,
            (UnknownType, UnknownType) => true,
            (ConstructedType first, ConstructedType second) => Same(first.Definition, second.Definition)
                && SameAll(first.TypeArguments, second.TypeArguments) && SameEnclosing(first.Enclosing, second.Enclosing, Same),
            (ITupleType first, ITupleType second) => SameAll(first.ElementTypes, second.ElementTypes),
            (UnionType first, UnionType second) => SameConstituents(first, second, Same),
            (FunctionType first, FunctionType second) => first.IsPure == second.IsPure
                && Same(first.ReturnType, second.ReturnType) && SameAll(first.ParameterTypes, second.ParameterTypes),
            (SpreadType first, SpreadType second) => Same(first.Operand, second.Operand),
            (LiftedType first, LiftedType second) => Same(first.Type, second.Type) && SameValue(first.Value, second.Value),
            (RefinedType first, RefinedType second) => ReferenceEquals(first.Declaration, second.Declaration)
                && Same(first.BaseType, second.BaseType) && !DistinctDeclarations.Among(first, second),
            (ConstructedType or ITupleType or UnionType or FunctionType or SpreadType or LiftedType or RefinedType, _) => false,
            (_, ConstructedType or ITupleType or UnionType or FunctionType or SpreadType or LiftedType or RefinedType) => false,
            _ => ConversionRelation.IsIdentity(left, right),
        };
    }

    /// <summary>
    /// Narrower than <see cref="Same"/>, which holds two refinements alike where their closings may still be proven
    /// equal: a union that is formed keeps both.
    /// </summary>
    public static bool DiffersAtMostInTupleNames(IMistType left, IMistType right)
    {
        if(ReferenceEquals(left, right))
        {
            return true;
        }

        return (left, right) switch
        {
            (INamedTupleType named, _) => DiffersAtMostInTupleNames(named.Underlying, right),
            (_, INamedTupleType named) => DiffersAtMostInTupleNames(left, named.Underlying),
            (IQualifiedType first, IQualifiedType second) => first.Ownership == second.Ownership
                && DiffersAtMostInTupleNames(first.ReferentType, second.ReferentType),
            (ConstructedType first, ConstructedType second) => ReferenceEquals(first.Definition, second.Definition)
                && first.ClrNonVectorArrayRank == second.ClrNonVectorArrayRank
                && AllDifferAtMostInTupleNames(first.TypeArguments, second.TypeArguments)
                && SameEnclosing(first.Enclosing, second.Enclosing, DiffersAtMostInTupleNames),
            (ITupleType first, ITupleType second) => AllDifferAtMostInTupleNames(first.ElementTypes, second.ElementTypes),
            (UnionType first, UnionType second) => SameConstituents(first, second, DiffersAtMostInTupleNames),
            (FunctionType first, FunctionType second) => first.IsPure == second.IsPure
                && ReferenceEquals(first.ClrDelegateType, second.ClrDelegateType)
                && DiffersAtMostInTupleNames(first.ReturnType, second.ReturnType)
                && AllDifferAtMostInTupleNames(first.ParameterTypes, second.ParameterTypes),
            _ => false,
        };
    }

    private static bool AllDifferAtMostInTupleNames(IReadOnlyList<IMistType> left, IReadOnlyList<IMistType> right)
    {
        return left.Count == right.Count && left.Zip(right).All(pair => DiffersAtMostInTupleNames(pair.First, pair.Second));
    }

    private static bool SameConstituents(UnionType left, UnionType right, Func<IMistType, IMistType, bool> same)
    {
        return left.Constituents.Count == right.Constituents.Count
            && left.Constituents.All(constituent => right.Constituents.Any(other => same(constituent, other)))
            && right.Constituents.All(constituent => left.Constituents.Any(other => same(other, constituent)));
    }

    private static bool SameEnclosing(ConstructedType? left, ConstructedType? right, Func<IMistType, IMistType, bool> same)
    {
        return left is null || right is null ? IsSelfClosed(left ?? right) : same(left, right);
    }

    /// <summary>
    /// Inside <c>B</c> of <c>K</c> and <c>V</c> a nested type has two spellings: the open definition, which a body
    /// writes, and that definition enclosed by <c>B</c> closed over its own parameters, which two swapping closings
    /// compose to. They are one type.
    /// </summary>
    public static IMistType AsItsBodyNamesIt(IMistType type)
    {
        return type is ConstructedType { TypeArguments.Count: 0, Enclosing: { } enclosing } nested && IsSelfClosed(enclosing) ? nested.Definition : type;
    }

    public static bool IsSelfClosed(ConstructedType? enclosing)
    {
        return enclosing is null
            || (enclosing.Definition is IHasTypeParameters definition
                && enclosing.TypeArguments.SequenceEqual(definition.TypeParametersList, ReferenceEqualityComparer.Instance)
                && IsSelfClosed(enclosing.Enclosing));
    }

    private static bool SameValue(object left, object right)
    {
        return left is TypePackValue first && right is TypePackValue second
            ? SameAll(first.Elements, second.Elements)
            : Equals(left, right);
    }

    private static bool SameAll(IReadOnlyList<IMistType> left, IReadOnlyList<IMistType> right)
    {
        return left.Count == right.Count && left.Zip(right).All(pair => Same(pair.First, pair.Second));
    }
}