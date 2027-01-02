using Mist.Generated;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

internal interface IArmPattern
{
    IMistType NarrowedType { get; }
}

internal readonly struct ArmTarget
{
    public IMistType? Type { get; }
    public bool IsFailed { get; }
    public IReadOnlyList<TypeResolution>? TupleElements { get; }

    public ArmTarget(IMistType? target, bool isFailed, IReadOnlyList<TypeResolution>? tupleElements)
    {
        Type = target;
        IsFailed = isFailed;
        TupleElements = tupleElements;
    }
}

internal readonly struct BoundArm
{
    public SwitchArmNode Node { get; }
    public IArmPattern Pattern { get; }
    public IFailureValue? Guard { get; }
    public IFailureValue Result { get; }

    public BoundArm(SwitchArmNode node, IArmPattern pattern, IFailureValue? guard, IFailureValue result)
    {
        Node = node;
        Pattern = pattern;
        Guard = guard;
        Result = result;
    }
}

internal interface ISwitchSteps
{
    ArmTarget Target { get; }
    IMistType ErrorType { get; }
    void RefuseEmpty();
    void RefuseTypes(CommonTypeDisagreement? found);
    IReadOnlyList<bool>? PayloadArms(IFailureValue scrutinee, IReadOnlyList<PatternNode> patterns);
    IFailureValue Projected(IFailureValue scrutinee, IReadOnlyList<PatternNode> patterns);
    IMistType PayloadType(ResultShape result);
    ResultShape? Matched(IFailureValue scrutinee);
    bool IsReported(IFailureValue value);
    void EnterArm();
    void LeaveArm();
    IArmPattern? BindPattern(PatternNode node, IMistType tested, bool isScrutineeFailed, ResultShape? matched);
    IArmPattern ThroughValue(PatternNode node, IArmPattern pattern, ResultShape result);
    IFailureValue BindGuard(VoidCoalescingNode node, ArmTarget target);
    IFailureValue Condition(IFailureValue guard);
    IFailureValue BindResult(ExpressionNode node, ArmTarget target);
    ICommonTypeContext Agreement(IReadOnlyList<BoundArm> arms);
    IFailureValue Convert(IFailureValue value, IMistType target);
    IFailureValue Switch(IFailureValue scrutinee, IReadOnlyList<BoundArm> arms, IMistType result);
    IFailureValue Error(IFailureValue? retained);
    IFailureValue Unresolved();
}

internal static class SwitchBinding
{
    public static IFailureValue Bind(
        SwitchExpressionSuffixPostfixSuffixNode node, IFailureValue scrutinee, ISwitchSteps steps, ITypeReading reading)
    {
        if(node.Arms is SwitchArmListNode written)
        {
            return BindArms(written, scrutinee, steps, reading);
        }

        steps.RefuseEmpty();
        return steps.Error(null);
    }

    private static IFailureValue BindArms(SwitchArmListNode written, IFailureValue scrutinee, ISwitchSteps steps, ITypeReading reading)
    {
        var count = 1 + written.SwitchArms.Length;
        var nodes = new List<SwitchArmNode>(count);
        var patterns = new List<PatternNode>(count);
        nodes.Add(written.SwitchArm);
        patterns.Add(written.SwitchArm.Pattern);
        foreach(var node in written.SwitchArms)
        {
            nodes.Add(node);
            patterns.Add(node.Pattern);
        }

        var subject = scrutinee;
        ResultShape? whole = null;
        var payloads = steps.PayloadArms(scrutinee, patterns);
        if(payloads is null)
        {
            subject = steps.Projected(scrutinee, patterns);
        }
        else
        {
            whole = ResultRecognition.ShapeOf(scrutinee.Type, reading);
        }

        var arms = new List<BoundArm>(count);
        for(var i = 0; i < count; i++)
        {
            ResultShape? payload = null;
            if(payloads is IReadOnlyList<bool> throughValue && throughValue[i])
            {
                payload = whole;
            }

            if(BindArm(nodes[i], subject, payload, steps) is BoundArm arm)
            {
                arms.Add(arm);
            }
            else
            {
                return steps.Unresolved();
            }
        }

        return Assemble(subject, arms, steps);
    }

    private static BoundArm? BindArm(SwitchArmNode node, IFailureValue subject, ResultShape? payload, ISwitchSteps steps)
    {
        steps.EnterArm();
        var arm = BindParts(node, subject, payload, steps);
        steps.LeaveArm();
        return arm;
    }

    private static BoundArm? BindParts(SwitchArmNode node, IFailureValue subject, ResultShape? payload, ISwitchSteps steps)
    {
        if(BindPattern(node.Pattern, subject, payload, steps) is IArmPattern pattern)
        {
            IFailureValue? guard = null;
            if(node.Guard is WhenGuardNode condition)
            {
                guard = steps.Condition(steps.BindGuard(condition.Condition, new ArmTarget(null, false, null)));
            }

            return new BoundArm(node, pattern, guard, steps.BindResult(node.Result, steps.Target));
        }

        return null;
    }

    private static IArmPattern? BindPattern(PatternNode node, IFailureValue subject, ResultShape? payload, ISwitchSteps steps)
    {
        if(payload is ResultShape result)
        {
            if(steps.BindPattern(node, steps.PayloadType(result), steps.IsReported(subject), result) is IArmPattern pattern)
            {
                return steps.ThroughValue(node, pattern, result);
            }

            return null;
        }

        return steps.BindPattern(node, subject.Type, steps.IsReported(subject), steps.Matched(subject));
    }

    private static IFailureValue Assemble(IFailureValue subject, IReadOnlyList<BoundArm> arms, ISwitchSteps steps)
    {
        var selected = steps.Target.Type ?? CommonType(arms, steps);

        if(selected is IMistType result)
        {
            if(AllReported(arms, steps))
            {
                return steps.Error(steps.Switch(subject, arms, result));
            }

            var converted = new List<BoundArm>(arms.Count);
            foreach(var arm in arms)
            {
                converted.Add(new BoundArm(arm.Node, arm.Pattern, arm.Guard, steps.Convert(arm.Result, result)));
            }

            return steps.Switch(subject, converted, result);
        }

        return steps.Error(steps.Switch(subject, arms, steps.ErrorType));
    }

    private static IMistType? CommonType(IReadOnlyList<BoundArm> arms, ISwitchSteps steps)
    {
        var agreement = steps.Agreement(arms);
        var common = CommonTypeDecision.Infer(agreement);
        if(common is null)
        {
            steps.RefuseTypes(CommonTypeDecision.Disagreement(agreement));
        }

        return common;
    }

    private static bool AllReported(IReadOnlyList<BoundArm> arms, ISwitchSteps steps)
    {
        foreach(var arm in arms)
        {
            if(!steps.IsReported(arm.Result))
            {
                return false;
            }
        }

        return true;
    }
}