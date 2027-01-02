using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

internal static partial class OperatorBinder
{
    private static Expression BindIs(
        IsExpressionRelationalNode node, BindingContext ctx, BuilderContext context)
    {
        return (Expression)AsIsBinding.BindIs(node, new AsIsSteps(ctx, context));
    }

    private static Expression BindAs(
        AsExpressionRelationalNode node, BindingContext ctx, BuilderContext context)
    {
        return (Expression)AsIsBinding.BindAs(node, new AsIsSteps(ctx, context), AsConversionFacts.Instance);
    }

    internal static MistDiagnostic? AsFinding(IMistType source, IMistType target)
    {
        return Classify(source, target).Kind is null ? ProgramModelDiagnostics.AsConversionNoRelationship : null;
    }

    internal static (AsConversionKind? Kind, IMistType? Constituent) Classify(
        IMistType source, IMistType target)
    {
        var classification = AsConversions.Classify(source, target, AsConversionFacts.Instance);
        return (classification.Kind, classification.Constituent);
    }

    private sealed class AsIsSteps(BindingContext ctx, BuilderContext context) : IAsIsSteps
    {
        private IReadOnlyList<SlotCapture> captures = [];

        public IFailureValue BindOperand(BitwiseOrNode node, IMistType? target)
        {
            using var frame = ctx.PushTargetType(target);
            return BindBitwiseOr(node, ctx, context);
        }

        public bool IsFailed(IFailureValue value)
        {
            return PriorFailure.Of((Expression)value);
        }

        public bool IsError(IMistType subject)
        {
            return subject is ErrorType;
        }

        public IFailureValue Unresolved(RelationalNode node)
        {
            return new UnresolvedExpression(node);
        }

        public IFailureValue Error(RelationalNode node)
        {
            return new ErrorExpression(node);
        }

        public IFailureValue Scrutinee(IFailureValue value, PatternNode pattern)
        {
            return ResultPatterns.Scrutinee((Expression)value, [pattern], ctx, context);
        }

        public IArmPattern? BindPattern(PatternNode node, IFailureValue scrutinee, bool isScrutineeFailed)
        {
            return PatternBinder.Bind(node, scrutinee.Type, ctx, context, isScrutineeFailed, ResultPatterns.Matched((Expression)scrutinee));
        }

        public bool IsPatternFailed(IArmPattern pattern)
        {
            return ((Pattern)pattern).IsFailed;
        }

        public IMistType BooleanType()
        {
            return context.Resolver.LookupWellKnown(WellKnownTypes.Boolean);
        }

        public IFailureValue MakeTest(IsExpressionRelationalNode node, IFailureValue scrutinee, IArmPattern pattern, IMistType resultType)
        {
            return new IsPatternExpression(node, (Expression)scrutinee, (Pattern)pattern, resultType);
        }

        public IMistType ResolveTarget(TypeReferenceNode node)
        {
            var values = new SlotValueBinder(ctx, context);
            captures = values.Captures;
            return context.Resolver.Resolve(node, ctx.Scope, values);
        }

        public void ReportUnrelated(AsExpressionRelationalNode node, IMistType source, IMistType target)
        {
            context.Diagnostics.ReportAtNodeTyped(
                ProgramModelDiagnostics.AsConversionNoRelationship, node, null,
                DiagnosticSnapshot.Type(source), DiagnosticSnapshot.Type(target));
        }

        public IMistType LiftOptional(IMistType target)
        {
            return OptionalLifting.Lift(
                target, context.Resolver.LookupWellKnown(WellKnownTypes.Void), context.ProgramModel.TypeInterner);
        }

        public IArmPattern? TestRefinement(IMistType target, AsExpressionRelationalNode node)
        {
            return PatternBinder.TestRefinement(target, node, ctx, context);
        }

        public IFailureValue MakeConversion(
            AsExpressionRelationalNode node, IFailureValue operand, IMistType target, AsConversionKind kind,
            IMistType? constituent, IMistType resultType, IArmPattern? refinement)
        {
            return new AsExpression(node, (Expression)operand, target, kind, constituent, resultType)
            {
                Captures = captures,
                Refinement = (Pattern?)refinement,
            };
        }
    }

    private sealed class AsConversionFacts : IAsConversionFacts
    {
        public static readonly AsConversionFacts Instance = new();

        private AsConversionFacts()
        {
        }

        public bool IsDependent(ITypeParameter slot)
        {
            return RefinementClosingFacts.Instance.IsDependent(slot);
        }

        public bool IsPack(ITypeParameter slot)
        {
            return RefinementClosingFacts.Instance.IsPack(slot);
        }

        public bool IsOfMethod(ITypeParameter slot)
        {
            return RefinementClosingFacts.Instance.IsOfMethod(slot);
        }

        public bool IsIdentity(IMistType source, IMistType target)
        {
            return ConversionRelation.IsIdentity(source, target);
        }

        public bool IsWithinAsItself(IMistType source, IMistType target)
        {
            return ConversionRelation.IsWithinAsItself(source, target);
        }

        public bool IsHeldAsItself(IMistType source, IMistType target)
        {
            return ConversionRelation.IsHeldAsItself(source, target);
        }

        public bool IsOptional(IUnionType union)
        {
            return OptionalUnion.IsOptional(union);
        }

        public IMistType? MatchConstituent(IUnionType union, IMistType target)
        {
            return PatternBinder.MatchConstituent((UnionType)union, target);
        }

        public bool RequiresErasedQualification(IMistType source, IMistType target)
        {
            return TypeIdentity.RequiresErasedQualification(source, target);
        }

        public bool IsUnknown(IMistType subject)
        {
            return subject is UnknownType;
        }

        public bool IsRefinement(IMistType argument)
        {
            return argument is RefinementArgument;
        }

        public object? LiftedValue(IMistType argument)
        {
            return (argument as LiftedType)?.Value;
        }

        public ISlotValues? ValuesOf(IMistType argument)
        {
            return SlotReads.Refinement(FactState.Empty, argument) is { } values ? new SlotAdmission(values) : null;
        }
    }

    private sealed class SlotAdmission(Admitted values) : ISlotValues
    {
        private readonly Admitted values = values;

        public bool Meets(ISlotValues other)
        {
            return !values.And(((SlotAdmission)other).values).Intervals.IsEmpty;
        }
    }
}