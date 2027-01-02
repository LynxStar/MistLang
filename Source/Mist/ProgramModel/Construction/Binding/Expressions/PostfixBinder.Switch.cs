using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

internal static partial class PostfixBinder
{
    private static Expression BindSwitch(
        SwitchExpressionSuffixPostfixSuffixNode node, Expression scrutinee, BindingContext ctx, BuilderContext context)
    {
        return (Expression)SwitchBinding.Bind(node, scrutinee, new SwitchSteps(node, ctx, context), TypeReading.Instance);
    }

    private sealed class SwitchSteps(
        SwitchExpressionSuffixPostfixSuffixNode node, BindingContext ctx, BuilderContext context) : ISwitchSteps
    {
        private readonly BodyScope enclosing = ctx.Scope;

        private TypeInterner Interner => context.ProgramModel.TypeInterner;

        public ArmTarget Target => new(ctx.TargetType, ctx.TargetTypeIsFailed, ctx.TupleTargetElements);

        public IMistType ErrorType => Model.Types.ErrorType.Instance;

        public void RefuseEmpty()
        {
            context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.SwitchExpressionNeedsAnArm, node, null);
        }

        public void RefuseTypes(CommonTypeDisagreement? found)
        {
            var disagreement = found ?? throw new InvalidOperationException();
            context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.SwitchArmsNoCommonType, node, null,
                DiagnosticSnapshot.Type(disagreement.First), DiagnosticSnapshot.Type(disagreement.Other));
        }

        public IReadOnlyList<bool>? PayloadArms(IFailureValue scrutinee, IReadOnlyList<PatternNode> patterns)
        {
            return ResultPatterns.MixedPayloadArms((Expression)scrutinee, patterns, ctx, context);
        }

        public IFailureValue Projected(IFailureValue scrutinee, IReadOnlyList<PatternNode> patterns)
        {
            return ResultPatterns.Scrutinee((Expression)scrutinee, patterns, ctx, context);
        }

        public IMistType PayloadType(ResultShape result)
        {
            return ResultPatterns.ValueType(Types(result), context);
        }

        public ResultShape? Matched(IFailureValue scrutinee)
        {
            return ResultPatterns.Matched((Expression)scrutinee) is { } result ? new ResultShape(result.Type, result.Success, result.Error) : null;
        }

        public bool IsReported(IFailureValue value)
        {
            return PriorFailure.Of((Expression)value);
        }

        public void EnterArm()
        {
            ctx.Scope = new BodyScope(enclosing);
        }

        public void LeaveArm()
        {
            ctx.Scope = enclosing;
        }

        public IArmPattern? BindPattern(PatternNode pattern, IMistType tested, bool isScrutineeFailed, ResultShape? matched)
        {
            return PatternBinder.Bind(pattern, tested, ctx, context, isScrutineeFailed, matched is { } result ? Types(result) : null);
        }

        public IArmPattern ThroughValue(PatternNode written, IArmPattern pattern, ResultShape result)
        {
            return ResultPatterns.ThroughValue(written, (Pattern)pattern, Types(result), context);
        }

        public IFailureValue BindGuard(VoidCoalescingNode condition, ArmTarget target)
        {
            using(Push(target))
            {
                return OperatorBinder.BindVoidCoalescing(condition, ctx, context);
            }
        }

        public IFailureValue Condition(IFailureValue guard)
        {
            return StatementBinder.AsCondition((Expression)guard, ctx.Scope, context);
        }

        public IFailureValue BindResult(ExpressionNode result, ArmTarget target)
        {
            using(Push(target))
            {
                return ExpressionBinder.BindExpression(result, ctx, context);
            }
        }

        public ICommonTypeContext Agreement(IReadOnlyList<BoundArm> arms)
        {
            return new CommonTypeContext([.. arms.Select(arm => (Expression)arm.Result)], context.Resolver.LookupWellKnown, Interner);
        }

        public IFailureValue Convert(IFailureValue value, IMistType target)
        {
            return ImplicitConversions.At((Expression)value, target, Interner, (ctx.Scope, context));
        }

        public IFailureValue Switch(IFailureValue scrutinee, IReadOnlyList<BoundArm> arms, IMistType result)
        {
            var bound = new List<SwitchArm>(arms.Count);
            foreach(var arm in arms)
            {
                bound.Add(new SwitchArm(arm.Node, (Pattern)arm.Pattern, (Expression?)arm.Guard, (Expression)arm.Result));
            }

            return new SwitchExpression(node, (Expression)scrutinee, bound, result);
        }

        public IFailureValue Error(IFailureValue? retained)
        {
            return new ErrorExpression(node, retained is null ? null : [(Expression)retained]);
        }

        public IFailureValue Unresolved()
        {
            return new UnresolvedExpression(node);
        }

        private BindingContext.TargetTypeScope Push(ArmTarget target)
        {
            return ctx.PushTargetType(target.Type, target.IsFailed, target.TupleElements);
        }

        private static ResultTypes Types(ResultShape result)
        {
            return new ResultTypes((ConstructedType)result.Type, result.Success, result.Error);
        }
    }
}