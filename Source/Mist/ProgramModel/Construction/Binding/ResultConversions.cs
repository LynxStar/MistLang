using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.ProgramModel.Construction.Binding;

internal sealed class ResultConversions(
    TypeInterner? interner, Int128? constant, TupleLiteralExpression? tuple = null, TupleArgumentConversion.Trials trials = default) : IResultConversions
{
    public bool IsIdentity(IMistType from, IMistType to)
    {
        return ConversionRelation.IsIdentity(from, to);
    }

    public bool Converts(IMistType from, IMistType to)
    {
        return ConversionClassifier.Classify(from, to, interner) is ConversionKind.Identity or ConversionKind.Implicit;
    }

    public bool ConstantFits(IMistType from, IMistType to)
    {
        return constant is { } value && ConstantConversion.Fits(value, from, to);
    }

    public bool AcceptsElements(IMistType target)
    {
        return tuple is not null && interner is not null && TupleArgumentConversion.Accepts(tuple, target, interner, trials);
    }
}