using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal sealed class RankingRelations : IRankingRelations
{
    public static RankingRelations Instance { get; } = new();

    public bool IsIdentity(IMistType left, IMistType right)
    {
        return ConversionRelation.IsIdentity(left, right);
    }

    public bool IsNarrower(IMistType source, IMistType target)
    {
        return ConversionRelation.IsNarrower(source, target);
    }

    public bool AgreesUpToUnknownValues(IMistType source, IMistType target)
    {
        return ConversionClassifier.AgreesUpToUnknownValues(source, target);
    }

    public bool IsVoid(IMistType result)
    {
        return OptionalUnion.IsVoid(result);
    }

    public IMistType? ArrayElement(IMistType array)
    {
        return LiteralBinder.ArrayElementType(array);
    }

    public IMistType? OptionalInner(IMistType written)
    {
        return OptionalUnion.InnerType(written);
    }
}