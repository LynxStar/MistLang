using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal static class CommonTypeInference
{
    public static IMistType? Infer(
        IReadOnlyList<Expression> values, Func<WellKnownType, IMistType> wellKnown, TypeInterner? interner = null)
    {
        return CommonTypeDecision.Infer(new CommonTypeContext(values, wellKnown, interner));
    }

    public static (IMistType First, IMistType Other) Disagreement(IReadOnlyList<Expression> values)
    {
        var disagreement = CommonTypeDecision.Disagreement(new CommonTypeContext(values, null, null))
            ?? throw new InvalidOperationException();
        return (disagreement.First, disagreement.Other);
    }
}

internal sealed class CommonTypeContext(
    IReadOnlyList<Expression> values, Func<WellKnownType, IMistType>? wellKnown, TypeInterner? interner) : ICommonTypeContext
{
    public int Count => values.Count;
    public IMistType FailureType => ErrorType.Instance;
    public int PrimitiveCount => WellKnownTypes.PrimitiveTypes.Length;

    public IMistType Type(int index)
    {
        return values[index].Type;
    }

    public bool IsFailed(int index)
    {
        return PriorFailure.Of(values[index]);
    }

    public bool IsTupleLiteral(int index)
    {
        return values[index] is TupleLiteralExpression;
    }

    public bool AcceptsTuple(int index, IMistType target)
    {
        return interner is not null && values[index] is TupleLiteralExpression tuple
            && TupleArgumentConversion.Accepts(tuple, target, interner);
    }

    public bool IsError(IMistType type)
    {
        return type is ErrorType;
    }

    public IMistType Normalized(IMistType type)
    {
        return ConversionClassifier.Normalized(type, interner);
    }

    public bool IsIdentity(IMistType left, IMistType right)
    {
        return ConversionRelation.IsIdentity(left, right);
    }

    public bool IsImplicit(IMistType source, IMistType target)
    {
        return ConversionClassifier.Classify(source, target, interner) is ConversionKind.Identity or ConversionKind.Implicit;
    }

    public bool IsFree(IMistType source, IMistType target)
    {
        return ConversionClassifier.IsFree(source, target, interner);
    }

    public bool IsNarrower(IMistType source, IMistType target)
    {
        return ConversionRelation.IsNarrower(source, target);
    }

    public IReadOnlyList<CommonTypeTarget> DeclaredOn(IMistType type)
    {
        return ConversionRelation.DeclaredOn(type)
            .Select(conversion => new CommonTypeTarget(conversion.Result, conversion.Operator.IsImplicit)).ToList();
    }

    public IMistType? EnumUnderlying(IMistType type)
    {
        return EnumClosings.Underlying(type);
    }

    public IReadOnlyList<IMistType> Bases(IMistType type)
    {
        return ConversionRelation.Bases(type).ToList();
    }

    public bool WidensNumerically(IMistType source, int primitive)
    {
        return ConversionRelation.WidensNumerically(source.FullyQualifiedName, WellKnownTypes.PrimitiveTypes[primitive].FullyQualifiedName);
    }

    public IMistType Primitive(int index)
    {
        return wellKnown!(WellKnownTypes.PrimitiveTypes[index]);
    }
}