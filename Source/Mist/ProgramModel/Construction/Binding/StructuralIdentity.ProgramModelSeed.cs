using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Construction.Binding;

public sealed class StructuralIdentity
{
    private readonly ITypeRelationFacts facts;
    private readonly Func<IMistType, IMistType, bool> same;
    private readonly Func<IMistType, IMistType, bool> ignoringNames;
    private readonly Func<IConstructedType, bool> selfClosed;

    public StructuralIdentity(ITypeRelationFacts facts)
    {
        this.facts = facts;
        same = Same;
        ignoringNames = DiffersAtMostInTupleNames;
        selfClosed = owner => IsSelfClosed(owner);
    }

    public bool Same(IMistType left, IMistType right)
    {
        var first = AsItsBodyNamesIt(left);
        var second = AsItsBodyNamesIt(right);
        if(ReferenceEquals(first, second))
        {
            return true;
        }

        if(facts.AsAlias(first) is ITypeAlias a && a.AliasedType is IMistType target)
        {
            return Same(target, second);
        }

        if(facts.AsAlias(second) is ITypeAlias b && b.AliasedType is IMistType other)
        {
            return Same(first, other);
        }

        if(facts.Construction(first) is IConstructedType x && HasAliasTarget(x))
        {
            return Same(facts.Expand(x), second);
        }

        if(facts.Construction(second) is IConstructedType y && HasAliasTarget(y))
        {
            return Same(first, facts.Expand(y));
        }

        if(first is IQualifiedType || second is IQualifiedType)
        {
            return first is IQualifiedType q && second is IQualifiedType r && q.Ownership == r.Ownership
                && Same(q.ReferentType, r.ReferentType);
        }

        if(first is INamedTupleType named)
        {
            return Same(named.Underlying, second);
        }

        if(second is INamedTupleType alsoNamed)
        {
            return Same(first, alsoNamed.Underlying);
        }

        if(facts.Pack(first) is IMistType pack && facts.Pack(second) is IMistType otherPack)
        {
            return ReferenceEquals(pack, otherPack) && facts.Index(first) == facts.Index(second);
        }

        if(facts.IsParameter(first))
        {
            return facts.IsParameter(second) && facts.SameParameter(first, second);
        }

        if(facts.IsParameter(second))
        {
            return false;
        }

        if(facts.IsUnknown(first) && facts.IsUnknown(second))
        {
            return true;
        }

        return CompareShape(first, second, same, false);
    }

    private bool HasAliasTarget(IConstructedType entity)
    {
        return facts.AsAlias(entity.Definition) is ITypeAlias alias && alias.AliasedType is not null;
    }

    public bool DiffersAtMostInTupleNames(IMistType left, IMistType right)
    {
        if(ReferenceEquals(left, right))
        {
            return true;
        }

        if(left is INamedTupleType first)
        {
            return DiffersAtMostInTupleNames(first.Underlying, right);
        }

        if(right is INamedTupleType second)
        {
            return DiffersAtMostInTupleNames(left, second.Underlying);
        }

        if(left is IQualifiedType a && right is IQualifiedType b)
        {
            return a.Ownership == b.Ownership && DiffersAtMostInTupleNames(a.ReferentType, b.ReferentType);
        }

        return CompareShape(left, right, ignoringNames, true);
    }

    private bool CompareShape(IMistType left, IMistType right, Func<IMistType, IMistType, bool> compare, bool namesOnly)
    {
        if(facts.Construction(left) is IConstructedType a && facts.Construction(right) is IConstructedType b)
        {
            if(namesOnly)
            {
                if(!ReferenceEquals(a.Definition, b.Definition) || !Equals(facts.ArrayRank(a), facts.ArrayRank(b)))
                {
                    return false;
                }
            }
            else if(!Same(a.Definition, b.Definition))
            {
                return false;
            }

            return TypePairing.Construction(a, b, compare, selfClosed, false);
        }

        if(left is ITupleType tuple && right is ITupleType otherTuple)
        {
            return TypePairing.Tuple(tuple, otherTuple, compare);
        }

        if(facts.Union(left) is IUnionType union && facts.Union(right) is IUnionType otherUnion)
        {
            return TypePairing.SameConstituents(union, otherUnion, compare);
        }

        if(facts.AsFunction(left) is IFunctionType f && facts.AsFunction(right) is IFunctionType g)
        {
            return f.IsPure == g.IsPure
                && (!namesOnly || ReferenceEquals(facts.DelegateType(f), facts.DelegateType(g)))
                && TypePairing.Signature(f, g, compare, false);
        }

        if(namesOnly)
        {
            return false;
        }

        if(facts.SpreadOperand(left) is IMistType x && facts.SpreadOperand(right) is IMistType y)
        {
            return Same(x, y);
        }

        if(facts.LiftedDomain(left) is IMistType domain && facts.LiftedDomain(right) is IMistType otherDomain)
        {
            return Same(domain, otherDomain) && SameValue(facts.LiftedValue(left), facts.LiftedValue(right));
        }

        if(facts.Refinement(left) is IRefinedType first && facts.Refinement(right) is IRefinedType second)
        {
            return ReferenceEquals(facts.Declaration(first), facts.Declaration(second))
                && Same(first.BaseType, second.BaseType) && !facts.Distinct(first, second);
        }

        return !IsStructure(left) && !IsStructure(right) && facts.IsIdentity(left, right);
    }

    private bool IsStructure(IMistType entity)
    {
        return facts.Construction(entity) is not null || entity is ITupleType || facts.Union(entity) is not null
            || facts.AsFunction(entity) is not null || facts.SpreadOperand(entity) is not null
            || facts.LiftedDomain(entity) is not null || facts.Refinement(entity) is not null;
    }

    private bool SameValue(object left, object right)
    {
        if(facts.PackElements(left) is IReadOnlyList<IMistType> first && facts.PackElements(right) is IReadOnlyList<IMistType> second)
        {
            return TypePairing.Pack(first, second, same);
        }

        return Equals(left, right);
    }

    public IMistType AsItsBodyNamesIt(IMistType entity)
    {
        if(facts.Construction(entity) is IConstructedType nested && nested.TypeArguments.Count == 0
            && nested.Enclosing is IConstructedType owner && IsSelfClosed(owner))
        {
            return nested.Definition;
        }

        return entity;
    }

    public bool IsSelfClosed(IConstructedType? enclosing)
    {
        if(enclosing is IConstructedType owner)
        {
            if(facts.Parameters(owner.Definition) is IReadOnlyList<IMistType> parameters)
            {
                var arguments = owner.TypeArguments;
                if(arguments.Count != parameters.Count)
                {
                    return false;
                }

                for(var i = 0; i < arguments.Count; i++)
                {
                    if(!ReferenceEquals(arguments[i], parameters[i]))
                    {
                        return false;
                    }
                }

                return IsSelfClosed(owner.Enclosing);
            }

            return false;
        }

        return true;
    }

    public bool HasQualification(IMistType entity)
    {
        if(entity is IQualifiedType)
        {
            return true;
        }

        if(facts.AsAlias(entity) is null && !IsStructure(entity))
        {
            return false;
        }

        if(facts.LiftedDomain(entity) is not null && facts.PackElements(facts.LiftedValue(entity)) is null)
        {
            return false;
        }

        return Visit(entity, facts.ReferenceSet());
    }

    private bool Visit(IMistType entity, HashSet<IMistType> visited)
    {
        if(!visited.Add(entity))
        {
            return false;
        }

        if(entity is IQualifiedType)
        {
            return true;
        }

        if(facts.AsAlias(entity) is ITypeAlias alias && alias.AliasedType is IMistType target)
        {
            return Visit(target, visited);
        }

        if(facts.Refinement(entity) is IRefinedType refined)
        {
            return Visit(refined.BaseType, visited);
        }

        if(facts.Construction(entity) is IConstructedType constructed)
        {
            return (facts.AsAlias(constructed.Definition) is not null && Visit(constructed.Definition, visited))
                || VisitAny(constructed.TypeArguments, visited)
                || (constructed.Enclosing is IConstructedType owner && Visit(owner, visited));
        }

        if(entity is ITupleType tuple)
        {
            return VisitAny(tuple.ElementTypes, visited);
        }

        if(facts.Union(entity) is IUnionType union)
        {
            return VisitAny(union.Constituents, visited);
        }

        if(facts.AsFunction(entity) is IFunctionType signature)
        {
            return Visit(signature.ReturnType, visited) || VisitAny(signature.ParameterTypes, visited);
        }

        if(facts.SpreadOperand(entity) is IMistType operand)
        {
            return Visit(operand, visited);
        }

        return facts.LiftedDomain(entity) is not null
            && facts.PackElements(facts.LiftedValue(entity)) is IReadOnlyList<IMistType> elements
            && VisitAny(elements, visited);
    }

    private bool VisitAny(IReadOnlyList<IMistType> items, HashSet<IMistType> visited)
    {
        for(var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            if(Visit(item, visited))
            {
                return true;
            }
        }

        return false;
    }

    public bool RequiresErasedQualification(IMistType source, IMistType target)
    {
        if((!HasQualification(source) && !HasQualification(target)) || facts.IsVoid(target)
            || facts.IsWithinAsItself(source, target))
        {
            return false;
        }

        if(facts.Union(source) is IUnionType union)
        {
            for(var i = 0; i < union.Constituents.Count; i++)
            {
                var part = union.Constituents[i];
                if(Same(part, target))
                {
                    return false;
                }
            }
        }

        return true;
    }
}