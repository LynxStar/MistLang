using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal sealed class LengthBindingFacts(TypeInterner interner, IReadOnlyList<Expression>? arguments = null) : ILengthFacts, ILengthArguments
{
    public int Count => arguments!.Count;

    public IMistType TypeAt(int position)
    {
        return arguments![position].Type;
    }

    public IMistType NormalizedUnrefined(IMistType type)
    {
        return ConversionClassifier.Normalized(Unrefined(type), interner);
    }

    public IMistType Unrefined(IMistType type)
    {
        return ConversionRelation.Unrefined(type);
    }

    public bool SupportsErasure(IMistType definition)
    {
        return WellKnownTypes.HasErasedLength(definition);
    }

    public bool IsUnknown(IMistType length)
    {
        return length is UnknownType or UnknownValueType;
    }

    public IMistType? OptionalInner(IMistType type)
    {
        return OptionalUnion.InnerType(type);
    }

    public IReadOnlyList<ITypeParameter>? Slots(IMistType definition)
    {
        return (definition as IHasTypeParameters)?.TypeParametersList;
    }

    public IMistType Unknown(IMistType domain)
    {
        return interner.GetOrCreateUnknownValue(domain);
    }

    public IMistType Construct(IMistType definition, IMistType element, IMistType length)
    {
        return interner.GetOrCreateConstructedType(definition, [element, length]);
    }

    public IMistType WithVoids(IMistType unsized, IMistType optional)
    {
        return interner.GetOrCreateUnionType([unsized, .. ((UnionType)optional).Constituents.Where(OptionalUnion.IsVoid)]);
    }

    public bool IsWithin(IMistType from, IMistType to)
    {
        return ConversionRelation.IsWithin(from, to);
    }

    public bool IsImplicit(IMistType from, IMistType to)
    {
        return ConversionRelation.IsImplicit(from, to);
    }

    public bool ClassifiesImplicit(IMistType from, IMistType to)
    {
        return ConversionClassifier.IsImplicit(from, to, interner);
    }
}