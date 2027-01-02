namespace Mist.ProgramModel.Contracts.Types;

public interface ITypeRelationFacts
{
    ITypeAlias? AsAlias(IMistType type);

    IConstructedType? Construction(IMistType type);

    IRefinedType? Refinement(IMistType type);

    IFunctionType? AsFunction(IMistType type);

    IUnionType? Union(IMistType type);

    IMistType? SpreadOperand(IMistType type);

    IMistType? LiftedDomain(IMistType type);

    object LiftedValue(IMistType type);

    IReadOnlyList<IMistType>? PackElements(object value);

    IMistType? Pack(IMistType type);

    int Index(IMistType type);

    bool IsParameter(IMistType type);

    bool IsUnknown(IMistType type);

    bool SameParameter(IMistType left, IMistType right);

    IReadOnlyList<IMistType>? Parameters(IMistType type);

    IMistType Declaration(IRefinedType type);

    int? ArrayRank(IConstructedType type);

    IMistType? DelegateType(IFunctionType type);

    IMistType Expand(IConstructedType type);

    bool Distinct(IMistType left, IMistType right);

    bool IsIdentity(IMistType left, IMistType right);

    bool IsWithinAsItself(IMistType source, IMistType target);

    bool IsVoid(IMistType type);

    HashSet<IMistType> ReferenceSet();
}