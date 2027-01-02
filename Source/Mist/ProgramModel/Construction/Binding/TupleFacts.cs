using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal class TupleElements : ITupleElements
{
    public static TupleElements Instance { get; } = new();

    protected TupleElements()
    {
    }

    public bool IsTuple(IFailureValue value)
    {
        return value is TupleLiteralExpression;
    }

    public bool IsLambda(IFailureValue value)
    {
        return value is UnboundLambdaExpression;
    }

    public IReadOnlyList<IFailureValue> ElementsOf(IFailureValue tuple)
    {
        return ((TupleLiteralExpression)tuple).Elements;
    }

    public bool AwaitsTarget(IMistType written)
    {
        return written is UnboundLambdaType or UnboundContextualType or MethodGroupType;
    }
}

internal sealed class TupleFacts(TypeInterner interner) : TupleElements, ITupleFacts
{
    public IRankingRelations Relations => RankingRelations.Instance;

    public IMistType Normalized(IMistType written)
    {
        return ConversionClassifier.Normalized(written, interner);
    }

    public bool IsSpread(IMistType element)
    {
        return element is SpreadType;
    }

    public bool IsFree(IMistType source, IMistType target)
    {
        return ConversionClassifier.IsFree(source, target, interner);
    }

    public bool IsImplicit(IMistType source, IMistType target)
    {
        return ConversionClassifier.IsImplicit(source, target, interner);
    }

    public ElementConversion Classify(IMistType source, IMistType target)
    {
        return ConversionClassifier.Classify(source, target, interner) switch
        {
            ConversionKind.Identity => ElementConversion.Identity,
            ConversionKind.Implicit => ElementConversion.Implicit,
            ConversionKind.Explicit => ElementConversion.Explicit,
            ConversionKind.Unclassified => ElementConversion.Unclassified,
            _ => ElementConversion.None,
        };
    }

    public IMistType Unrefined(IRefinedType refined)
    {
        return ConversionRelation.Unrefined(refined);
    }

    public bool ConstantFits(IFailureValue value, IMistType target)
    {
        return ConstantConversion.Fits((Expression)value, target);
    }
}

internal sealed class TupleLambdas(ILambdaTrials trials) : ITupleLambdas
{
    public static TupleLambdas? Of(ILambdaTrials? trials)
    {
        return trials is null ? null : new TupleLambdas(trials);
    }

    public bool Fits(IFailureValue lambda, IMistType slot)
    {
        return trials.Fits((UnboundLambdaExpression)lambda, slot);
    }

    public int Compare(IFailureValue lambda, IMistType left, IMistType right)
    {
        return trials.Compare((UnboundLambdaExpression)lambda, left, right);
    }
}