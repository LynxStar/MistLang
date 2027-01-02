using Mist.Generated;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Resolution;

internal interface IArrayTypes
{
    IMistType ArrayDefinition();
    IMistType Lift(int length);
    IMistType UnknownLength();
    IMistType Intern(IMistType definition, IMistType element, IMistType length);
    bool IsError(IMistType type);
    IMistType IntDomain();
    IMistType Unrefined(IMistType domain);
    IMistType ParameterLength(IParameter parameter, IMistType domain, QualifiedIdentifierNode name);
    IMistType NotReadonly(IParameter parameter, QualifiedIdentifierNode name);
    IMistType UnsupportedType(SingleTypeRefNode node);
}

internal interface IArraySite
{
    IArrayTypes Types();
    int? Decode(string text);
    IMistType OutOfRange(SizedArrayRankArrayRankSuffixNode rank);
    IMistType MissingArray(SyntaxNode node);
    IReadOnlyList<ITypeParameter>? Slots(IMistType definition);
    bool IsDependent(ITypeParameter slot);
    ArrayRankSuffixNode? OwnRank();
    IReadOnlyList<IParameter>? Parameters();
    IMistType? Slot(QualifiedIdentifierNode name, ITypeParameter slot, IReadOnlyList<IParameter>? parameters);
    IMistType Refinement(QualifiedIdentifierNode name, ITypeParameter slot);
    bool IsParameterLength(IMistType length);
    void Record(IMistType definition, IMistType element, IMistType length, NamedSizedArrayRankArrayRankSuffixNode rank);
    IMistType Lookup(string name, SpreadSingleTypeRefSingleTypeRefNode node);
    void Fail();
    bool IsPackParameter(IMistType type);
    bool IsLiftedPack(IMistType type);
    IMistType WrapSpread(IMistType type);
    IMistType NotPack(string name, SpreadSingleTypeRefSingleTypeRefNode node);
}

internal static class ArrayRankResolution
{
    public static ArrayRankSuffixNode? RankOf(SingleTypeRefNode node)
    {
        if(node is PrimitiveSingleTypeRefSingleTypeRefNode primitive)
        {
            return primitive.ArrayRank;
        }

        if(node is NamedSingleTypeRefSingleTypeRefNode named)
        {
            return named.ArrayRank;
        }

        if(node is NestedGenericSingleTypeRefSingleTypeRefNode nested)
        {
            return nested.ArrayRank;
        }

        if(node is ParenthesizedTypeRefSingleTypeRefNode grouped)
        {
            return grouped.ArrayRank;
        }

        if(node is FuncSingleTypeRefSingleTypeRefNode function)
        {
            return function.ArrayRank;
        }

        if(node is ResultlessFuncSingleTypeRefSingleTypeRefNode action)
        {
            return action.ArrayRank;
        }

        return null;
    }

    public static NamedSizedArrayRankArrayRankSuffixNode? ReturnRank(TypeReferenceNode node, bool optional)
    {
        if(node.SingleTypeRefs.Length != 0 || optional)
        {
            return null;
        }

        if(node.First is ResultlessFuncSingleTypeRefSingleTypeRefNode action && action.QUESTION is not null)
        {
            return null;
        }

        if(RankOf(node.First) is NamedSizedArrayRankArrayRankSuffixNode rank)
        {
            return rank;
        }

        return null;
    }

    public static IParameter? Find(QualifiedIdentifierNode name, IReadOnlyList<IParameter>? parameters)
    {
        if(name.IDENTIFIERs.Length == 0 && parameters is IReadOnlyList<IParameter> values)
        {
            for(var i = 0; i < values.Count; i++)
            {
                var candidate = values[i];
                if(candidate.Name == name.IDENTIFIER.Lexeme)
                {
                    return candidate;
                }
            }
        }

        return null;
    }

    public static IMistType ReturnLength(IParameter parameter, ITypeParameter slot, QualifiedIdentifierNode name, IArrayTypes types)
    {
        if(!parameter.Modifier.IsReadonly || parameter.Modifier.IsRef)
        {
            return types.NotReadonly(parameter, name);
        }

        if(slot.Domain is IMistType domain)
        {
            return types.ParameterLength(parameter, types.Unrefined(domain), name);
        }

        return types.ParameterLength(parameter, types.IntDomain(), name);
    }

    public static IMistType ArrayOf(IMistType element, int? length, IArrayTypes types)
    {
        IMistType? argument = null;
        if(length is int known)
        {
            argument = types.Lift(known);
        }

        return Construct(types.ArrayDefinition(), element, argument, types);
    }

    public static IMistType Construct(IMistType definition, IMistType element, IMistType? length, IArrayTypes types)
    {
        if(types.IsError(definition))
        {
            return definition;
        }

        if(length is IMistType supplied)
        {
            return types.Intern(definition, element, supplied);
        }

        return types.Intern(definition, element, types.UnknownLength());
    }

    public static IMistType Resolve(SingleTypeRefNode node, IMistType element, IArraySite site)
    {
        var rank = RankOf(node);
        if(rank is NamedSizedArrayRankArrayRankSuffixNode named)
        {
            return NamedLength(named, element, site);
        }

        int? length = null;
        if(rank is SizedArrayRankArrayRankSuffixNode sized)
        {
            length = site.Decode(sized.Size.Lexeme);
            if(length is null)
            {
                return site.OutOfRange(sized);
            }
        }

        var array = ArrayOf(element, length, site.Types());
        if(site.Types().IsError(array))
        {
            return site.MissingArray(node);
        }

        return array;
    }

    public static IMistType NamedLength(NamedSizedArrayRankArrayRankSuffixNode rank, IMistType element, IArraySite site)
    {
        var types = site.Types();
        var definition = types.ArrayDefinition();
        if(site.Slots(definition) is IReadOnlyList<ITypeParameter> slots && slots.Count == 2 && site.IsDependent(slots[1]))
        {
            var slot = slots[1];
            IReadOnlyList<IParameter>? parameters = null;
            if(ReferenceEquals(rank, site.OwnRank()))
            {
                parameters = site.Parameters();
            }

            var length = site.Slot(rank.Length, slot, parameters) ?? site.Refinement(rank.Length, slot);
            if(types.IsError(length))
            {
                if(Find(rank.Length, parameters) is not null)
                {
                    return length;
                }
            }
            else if(!site.IsParameterLength(length))
            {
                site.Record(definition, element, length, rank);
            }

            return Construct(types.ArrayDefinition(), element, length, types);
        }

        return site.MissingArray(rank);
    }

    public static IMistType Spread(SpreadSingleTypeRefSingleTypeRefNode node, IArraySite site)
    {
        var name = QualifiedNameHelper.Build(node.Name);
        var operand = site.Lookup(name, node);
        if(site.Types().IsError(operand))
        {
            site.Fail();
            return operand;
        }

        if(site.IsPackParameter(operand) || site.IsLiftedPack(operand))
        {
            return site.WrapSpread(operand);
        }

        return site.NotPack(name, node);
    }

    public static IMistType Unsupported(SingleTypeRefNode node, IArrayTypes types)
    {
        return types.UnsupportedType(node);
    }
}