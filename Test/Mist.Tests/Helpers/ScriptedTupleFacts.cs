using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;

namespace Mist.Tests.Helpers;

internal sealed class ScriptedElement(IMistType type) : IFailureValue
{
    public IMistType Type { get; } = type;
    public string Form { get; init; } = "value";
    public IReadOnlyList<ScriptedElement>? Elements { get; init; }
}

internal sealed class ScriptedLambdas : ITupleLambdas
{
    public int Order { get; init; }
    public HashSet<IMistType> Fitting { get; } = [];
    public List<IMistType> Tried { get; } = [];

    public bool Fits(IFailureValue lambda, IMistType slot)
    {
        Tried.Add(slot);
        return Fitting.Contains(slot);
    }

    public int Compare(IFailureValue lambda, IMistType left, IMistType right)
    {
        return Order;
    }
}

internal sealed class ScriptedTupleFacts : ITupleFacts
{
    public Dictionary<IMistType, IMistType> Normal { get; } = [];
    public Dictionary<(IMistType, IMistType), ElementConversion> Kinds { get; } = [];
    public HashSet<IMistType> Spreads { get; } = [];
    public HashSet<IMistType> Deferred { get; } = [];
    public HashSet<(IMistType, IMistType)> Free { get; } = [];
    public HashSet<(IFailureValue, IMistType)> Constants { get; } = [];
    public ScriptedRelations Relation { get; } = new();

    public IRankingRelations Relations => Relation;

    public bool IsTuple(IFailureValue value)
    {
        return ((ScriptedElement)value).Elements is not null;
    }

    public bool IsLambda(IFailureValue value)
    {
        return ((ScriptedElement)value).Form == "lambda";
    }

    public IReadOnlyList<IFailureValue> ElementsOf(IFailureValue tuple)
    {
        return ((ScriptedElement)tuple).Elements!;
    }

    public bool AwaitsTarget(IMistType written)
    {
        return Deferred.Contains(written);
    }

    public IMistType Normalized(IMistType written)
    {
        return Normal.GetValueOrDefault(written, written);
    }

    public bool IsSpread(IMistType element)
    {
        return Spreads.Contains(element);
    }

    public bool IsFree(IMistType source, IMistType target)
    {
        return Free.Contains((source, target));
    }

    public bool IsImplicit(IMistType source, IMistType target)
    {
        return Classify(source, target) is ElementConversion.Identity or ElementConversion.Implicit;
    }

    public ElementConversion Classify(IMistType source, IMistType target)
    {
        return Kinds.GetValueOrDefault((source, target), ElementConversion.None);
    }

    public IMistType Unrefined(IRefinedType refined)
    {
        return refined.BaseType;
    }

    public bool ConstantFits(IFailureValue value, IMistType target)
    {
        return Constants.Contains((value, target));
    }

    internal sealed class ScriptedRelations : IRankingRelations
    {
        public HashSet<(IMistType, IMistType)> Same { get; } = [];
        public HashSet<(IMistType, IMistType)> Narrower { get; } = [];

        public bool IsIdentity(IMistType left, IMistType right)
        {
            return ReferenceEquals(left, right) || Same.Contains((left, right)) || Same.Contains((right, left));
        }

        public bool IsNarrower(IMistType source, IMistType target)
        {
            return Narrower.Contains((source, target));
        }

        public bool AgreesUpToUnknownValues(IMistType source, IMistType target)
        {
            return false;
        }

        public bool IsVoid(IMistType result)
        {
            return false;
        }

        public IMistType? ArrayElement(IMistType array)
        {
            return null;
        }

        public IMistType? OptionalInner(IMistType written)
        {
            return null;
        }
    }
}