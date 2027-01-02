using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal sealed class InferenceConversions(TypeInterner? interner) : IInferenceConversions
{
    public static InferenceConversions WithoutInterner { get; } = new(null);

    public bool IsIdentity(IMistType left, IMistType right)
    {
        return ConversionRelation.IsIdentity(left, right);
    }

    public bool IsImplicit(IMistType source, IMistType target)
    {
        return ConversionClassifier.IsImplicit(source, target, interner);
    }

    public IMistType Unrefined(IMistType candidate)
    {
        return ConversionRelation.Unrefined(candidate);
    }
}