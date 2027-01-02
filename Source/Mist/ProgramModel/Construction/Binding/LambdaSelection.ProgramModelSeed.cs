using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal interface ILambdaTrialFacts
{
    IMistType Error { get; }
    IMistType Unbound { get; }
    bool RetainTask { get; }
    bool IsLambda(IFailureValue value);
    bool IsAsync(IFailureValue lambda);
    bool Foreign(IFailureValue lambda);
    IFailureValue? Result(IFailureValue lambda);
    bool IsImplicitInvocation(IFailureValue value);
    IMistType? Dropped(IFailureValue value);
    IFunctionType? Target(IMistType target);
    int ParameterCount(IFailureValue lambda);
    IMistType Parameter(IFailureValue lambda, int index);
    bool Identity(IMistType left, IMistType right);
    bool Admits(IMistType source, IMistType target);
    IFailureValue Bind(IFailureValue lambda, IReadOnlyList<IMistType> inputs);
    IMistType Signature(IReadOnlyList<IMistType> inputs, IMistType result, bool isPure);
    IMistType Yielded(IMistType result, bool asynchronous);
    bool IsVoid(IMistType target);
    bool AllReturns(IFailureValue lambda, Func<IFailureValue, bool> visit);
    int ArmCount(IFailureValue value);
    IFailureValue Arm(IFailureValue value, int index);
    bool Converted(IFailureValue value);
    bool Implicit(IMistType source, IMistType target);
    bool Constant(IFailureValue value, IMistType target);
    bool TupleFits(IFailureValue value, IMistType target);
    bool TupleLiteral(IFailureValue value);
    bool TupleType(IMistType target);
    IMistType? TupleTarget(IFailureValue value, IMistType target);
    int CompareTuple(IFailureValue value, IMistType left, IMistType right);
    int CompareConversions(IMistType source, IMistType left, IMistType right);
}

internal readonly struct LambdaComparison
{
    public IMistType Source { get; }
    public int? TupleOrder { get; }

    public LambdaComparison(IMistType source, int? order)
    {
        Source = source;
        TupleOrder = order;
    }
}

internal static class LambdaSelection
{
    public static IMistType? Natural(bool failed, IMistType? signature, IMistType error)
    {
        if(!failed && signature is IFunctionType shape && !ReferenceEquals(shape.ReturnType, error))
        {
            return shape;
        }

        return null;
    }

    public static IMistType Inferred(IFailureValue bound, ILambdaTrialFacts facts)
    {
        if(facts.IsLambda(bound) && bound.Type is IFunctionType shape)
        {
            if(facts.RetainTask && facts.Result(bound) is IFailureValue value
                && facts.IsImplicitInvocation(value) && facts.Dropped(value) is IMistType task)
            {
                return task;
            }

            return shape.ReturnType;
        }

        return facts.Error;
    }

    public static bool Fits(IFailureValue bound, bool failed, IMistType target, ILambdaTrialFacts facts)
    {
        if(failed || !facts.IsLambda(bound) || facts.Foreign(bound))
        {
            return false;
        }

        if(facts.Target(target) is IFunctionType shape)
        {
            if(facts.ParameterCount(bound) != shape.ParameterTypes.Count)
            {
                return false;
            }

            for(var i = 0; i < shape.ParameterTypes.Count; i++)
            {
                if(!Same(facts.Parameter(bound, i), shape.ParameterTypes[i], facts))
                {
                    return false;
                }
            }

            var expected = facts.Yielded(shape.ReturnType, facts.IsAsync(bound));
            return facts.IsVoid(expected) || facts.AllReturns(bound, value => Converts(value, expected, facts));
        }

        return facts.Admits(bound.Type, target);
    }

    private static bool Same(IMistType left, IMistType right, ILambdaTrialFacts facts)
    {
        return ReferenceEquals(left, right) || facts.Identity(left, right);
    }

    private static bool SameInputs(IReadOnlyList<IMistType> left, IReadOnlyList<IMistType> right, ILambdaTrialFacts facts)
    {
        if(left.Count != right.Count)
        {
            return false;
        }

        for(var i = 0; i < left.Count; i++)
        {
            if(!Same(left[i], right[i], facts))
            {
                return false;
            }
        }

        return true;
    }

    private static bool Converts(IFailureValue value, IMistType expected, ILambdaTrialFacts facts)
    {
        if(facts.ArmCount(value) >= 0)
        {
            var leaves = new List<IFailureValue>();
            Collect(value, leaves, facts);
            foreach(var leaf in leaves)
            {
                if(!facts.TupleLiteral(leaf))
                {
                    return ConvertsWhole(value, expected, facts);
                }
            }

            foreach(var leaf in leaves)
            {
                if(!ConvertsWhole(leaf, expected, facts))
                {
                    return false;
                }
            }

            return true;
        }

        return ConvertsWhole(value, expected, facts);
    }

    private static void Collect(IFailureValue value, List<IFailureValue> leaves, ILambdaTrialFacts facts)
    {
        var count = facts.ArmCount(value);
        if(count < 0)
        {
            leaves.Add(value);
            return;
        }

        for(var i = 0; i < count; i++)
        {
            Collect(facts.Arm(value, i), leaves, facts);
        }
    }

    private static bool ConvertsWhole(IFailureValue value, IMistType expected, ILambdaTrialFacts facts)
    {
        return facts.Converted(value)
            || (!ReferenceEquals(value.Type, facts.Error) && facts.Implicit(value.Type, expected))
            || facts.Constant(value, expected)
            || facts.TupleFits(value, expected);
    }

    public static int Compare(IFailureValue lambda, IMistType left, IMistType right, ILambdaTrialFacts facts)
    {
        var comparison = ComparisonSource(lambda, left, right, facts);
        return comparison.TupleOrder ?? facts.CompareConversions(comparison.Source, left, right);
    }

    public static LambdaComparison ComparisonSource(IFailureValue lambda, IMistType left, IMistType right, ILambdaTrialFacts facts)
    {
        if(facts.Target(left) is IFunctionType first && facts.Target(right) is IFunctionType second
            && SameInputs(first.ParameterTypes, second.ParameterTypes, facts))
        {
            var bound = facts.Bind(lambda, first.ParameterTypes);
            var result = Inferred(bound, facts);
            if(!ReferenceEquals(result, facts.Error))
            {
                var source = facts.Signature(first.ParameterTypes, result, first.IsPure || second.IsPure);
                return new LambdaComparison(source, LambdaTupleOrder.Compare(bound, first.ReturnType, second.ReturnType, facts));
            }
        }

        return new LambdaComparison(facts.Unbound, null);
    }
}

internal sealed class LambdaTupleOrder
{
    private readonly ILambdaTrialFacts facts;
    private readonly IMistType left;
    private readonly IMistType right;
    private readonly bool leftTuple;
    private readonly bool rightTuple;
    private int better;
    private bool conflict;

    private LambdaTupleOrder(ILambdaTrialFacts facts, IMistType left, IMistType right, bool leftTuple, bool rightTuple)
    {
        this.facts = facts;
        this.left = left;
        this.right = right;
        this.leftTuple = leftTuple;
        this.rightTuple = rightTuple;
        better = 0;
        conflict = false;
    }

    public static int? Compare(IFailureValue bound, IMistType left, IMistType right, ILambdaTrialFacts facts)
    {
        var first = facts.Yielded(left, facts.IsAsync(bound));
        var second = facts.Yielded(right, facts.IsAsync(bound));
        var firstTuple = facts.TupleType(first);
        var secondTuple = facts.TupleType(second);
        if(!firstTuple && !secondTuple)
        {
            return null;
        }

        var order = new LambdaTupleOrder(facts, first, second, firstTuple, secondTuple);
        if(facts.AllReturns(bound, order.Visit) && order.better != 0)
        {
            return order.better;
        }

        // Conflicting leaves settle a tie. Absence lets ordinary conversion ranking decide.
        if(order.conflict)
        {
            return 0;
        }

        return null;
    }

    private bool Visit(IFailureValue value)
    {
        var count = facts.ArmCount(value);
        if(count >= 0)
        {
            for(var i = 0; i < count; i++)
            {
                if(!Visit(facts.Arm(value, i)))
                {
                    return false;
                }
            }

            return true;
        }

        if(!facts.TupleLiteral(value))
        {
            return false;
        }

        var first = Target(value, left, leftTuple);
        var second = Target(value, right, rightTuple);
        var comparison = Preference(value, first, second);
        if(comparison != 0)
        {
            if(better != 0 && better != comparison)
            {
                conflict = true;
                return false;
            }

            better = comparison;
        }

        return true;
    }

    private IMistType Target(IFailureValue value, IMistType target, bool tuple)
    {
        if(tuple)
        {
            return target;
        }

        return facts.TupleTarget(value, target) ?? target;
    }

    private int Preference(IFailureValue value, IMistType first, IMistType second)
    {
        var discard = facts.IsVoid(first);
        if(discard != facts.IsVoid(second))
        {
            if(discard)
            {
                return 1;
            }

            return -1;
        }

        return facts.CompareTuple(value, first, second);
    }
}