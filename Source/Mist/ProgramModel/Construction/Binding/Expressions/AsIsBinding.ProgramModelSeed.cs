using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

internal interface IAsIsSteps
{
    IFailureValue BindOperand(BitwiseOrNode node, IMistType? target);
    bool IsFailed(IFailureValue value);
    bool IsError(IMistType subject);
    IFailureValue Unresolved(RelationalNode node);
    IFailureValue Error(RelationalNode node);
    IFailureValue Scrutinee(IFailureValue value, PatternNode pattern);
    IArmPattern? BindPattern(PatternNode node, IFailureValue scrutinee, bool isScrutineeFailed);
    bool IsPatternFailed(IArmPattern pattern);
    IMistType BooleanType();
    IFailureValue MakeTest(IsExpressionRelationalNode node, IFailureValue scrutinee, IArmPattern pattern, IMistType resultType);
    IMistType ResolveTarget(TypeReferenceNode node);
    void ReportUnrelated(AsExpressionRelationalNode node, IMistType source, IMistType target);
    IMistType LiftOptional(IMistType target);
    IArmPattern? TestRefinement(IMistType target, AsExpressionRelationalNode node);
    IFailureValue MakeConversion(AsExpressionRelationalNode node, IFailureValue operand, IMistType target, AsConversionKind kind,
        IMistType? constituent, IMistType resultType, IArmPattern? refinement);
}

internal static class AsIsBinding
{
    public static IFailureValue BindIs(IsExpressionRelationalNode node, IAsIsSteps steps)
    {
        var scrutinee = steps.Scrutinee(steps.BindOperand(node.Left, null), node.Pattern);
        if(steps.BindPattern(node.Pattern, scrutinee, steps.IsFailed(scrutinee)) is IArmPattern pattern)
        {
            if(steps.IsError(pattern.NarrowedType) && (steps.IsPatternFailed(pattern) || steps.IsFailed(scrutinee)))
            {
                return steps.Error(node);
            }

            return steps.MakeTest(node, scrutinee, pattern, steps.BooleanType());
        }

        return steps.Unresolved(node);
    }

    public static IFailureValue BindAs(AsExpressionRelationalNode node, IAsIsSteps steps, IAsConversionFacts facts)
    {
        var operand = steps.BindOperand(node.Left, null);
        var target = steps.ResolveTarget(node.TargetType);
        if(steps.IsError(operand.Type) || steps.IsError(target))
        {
            return steps.Error(node);
        }

        var classification = AsConversions.Classify(operand.Type, target, facts);
        if(classification.Kind is AsConversionKind kind)
        {
            var resultType = target;
            if(!IsProvable(kind))
            {
                resultType = steps.LiftOptional(target);
            }

            IArmPattern? refinement = null;
            if(kind == AsConversionKind.UnionExtraction)
            {
                refinement = steps.TestRefinement(target, node);
            }

            return steps.MakeConversion(node, operand, target, kind, classification.Constituent, resultType, refinement);
        }

        steps.ReportUnrelated(node, operand.Type, target);
        return steps.Error(node);
    }

    private static bool IsProvable(AsConversionKind kind)
    {
        return kind is AsConversionKind.Identity or AsConversionKind.Widening;
    }
}