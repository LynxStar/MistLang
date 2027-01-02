using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal sealed class TypeRelationFacts : ITypeRelationFacts
{
    public ITypeAlias? AsAlias(IMistType type)
    {
        return type as TypeAlias;
    }

    public IConstructedType? Construction(IMistType type)
    {
        return type as ConstructedType;
    }

    public IRefinedType? Refinement(IMistType type)
    {
        return type as RefinedType;
    }

    public IFunctionType? AsFunction(IMistType type)
    {
        return type as FunctionType;
    }

    public IUnionType? Union(IMistType type)
    {
        return type as UnionType;
    }

    public IMistType? SpreadOperand(IMistType type)
    {
        return (type as SpreadType)?.Operand;
    }

    public IMistType? LiftedDomain(IMistType type)
    {
        return (type as LiftedType)?.Type;
    }

    public object LiftedValue(IMistType type)
    {
        return ((LiftedType)type).Value;
    }

    public IReadOnlyList<IMistType>? PackElements(object value)
    {
        return value is TypePackValue pack ? TypeParts.Elements(pack).Items : null;
    }

    public IMistType? Pack(IMistType type)
    {
        return (type as PackElementType)?.Pack;
    }

    public int Index(IMistType type)
    {
        return ((PackElementType)type).Index;
    }

    public bool IsParameter(IMistType type)
    {
        return type is TypeParameter;
    }

    public bool IsUnknown(IMistType type)
    {
        return type is UnknownType;
    }

    public bool SameParameter(IMistType left, IMistType right)
    {
        return ((TypeParameter)left).IsSameParameter(right);
    }

    public IReadOnlyList<IMistType>? Parameters(IMistType type)
    {
        return (type as IHasTypeParameters)?.TypeParametersList;
    }

    public IMistType Declaration(IRefinedType type)
    {
        return ((RefinedType)type).Declaration;
    }

    public int? ArrayRank(IConstructedType type)
    {
        return ((ConstructedType)type).ClrNonVectorArrayRank;
    }

    public IMistType? DelegateType(IFunctionType type)
    {
        return ((FunctionType)type).ClrDelegateType;
    }

    public IMistType Expand(IConstructedType type)
    {
        return AliasTransparency.Expand(type, interner: null);
    }

    public bool Distinct(IMistType left, IMistType right)
    {
        return DistinctDeclarations.Among(left, right);
    }

    public bool IsIdentity(IMistType left, IMistType right)
    {
        return ConversionRelation.IsIdentity(left, right);
    }

    public bool IsWithinAsItself(IMistType source, IMistType target)
    {
        return ConversionRelation.IsWithinAsItself(source, target);
    }

    public bool IsVoid(IMistType type)
    {
        return OptionalUnion.IsVoid(type);
    }

    public HashSet<IMistType> ReferenceSet()
    {
        return new(ReferenceEqualityComparer.Instance);
    }
}