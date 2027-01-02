using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.ProgramModel.Construction.Binding;

internal sealed class UnionFacts(IUnionRepresentation? representation, Expression? value) : IUnionFacts
{
    public bool HasRepresentation => representation is not null;
    public bool Literal => value is TupleLiteralExpression;
    public IMistType? WrittenType => value?.Type;
    public IMistType? WrittenTarget => (value as TupleLiteralExpression)?.UnionEntry?.Target;
    public IMistType? WrittenMember => (value as TupleLiteralExpression)?.UnionEntry?.Constituent;

    public IMistType Inner(IMistType entity)
    {
        return ConvertedValue.Inner(entity);
    }

    public bool Same(IMistType left, IMistType right)
    {
        return ConversionRelation.IsIdentity(left, right);
    }

    public bool Free(IMistType origin, IMistType destination)
    {
        return ConversionClassifier.IsFree(origin, destination, interner: null);
    }

    public bool Identity(IMistType origin, IMistType destination)
    {
        return ConversionClassifier.Classify(origin, destination) is ConversionKind.Identity;
    }

    public bool Spelt(IMistType left, IMistType right)
    {
        return representation!.Spelt(left, right);
    }

    public bool Proven(IMistType origin, IMistType destination)
    {
        return representation!.Check(origin, destination).IsProven;
    }

    public bool WrittenProven(IMistType destination)
    {
        return representation!.Check(value!, destination).IsProven;
    }
}