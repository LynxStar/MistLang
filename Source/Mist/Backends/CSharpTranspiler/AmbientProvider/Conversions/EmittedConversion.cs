using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.Backends.CSharpTranspiler.AmbientProvider.Conversions;

internal static class EmittedConversion
{
    public static ConversionEvidence BeyondMist(Expression value, IMistType target, TypeInterner interner)
    {
        var constant = Constant(value, Plain(target, interner));
        if(constant.IsProven)
        {
            return constant;
        }

        if(IntegralConstant.Fold(value) is { } number && CastOperatorSelection.Implicit(value.Type, target, interner, number).Count == 1)
        {
            return ConversionEvidence.Proven(ConversionReason.Operator);
        }

        if(EmittedType.IsDynamic(value, interner))
        {
            return ConversionEvidence.Possible(ConversionReason.Dynamic);
        }

        var from = Plain(value.Type, interner);
        var to = Plain(target, interner);
        return !constant.IsImpossible ? constant
            : EmittedType.IsDynamic(to) ? ConversionEvidence.Possible(ConversionReason.Dynamic)
            : EmittedType.IsForeign(from) && EmittedType.IsForeign(to) ? ConversionEvidence.Possible(ConversionReason.ForeignType)
            : ConversionEvidence.Impossible();
    }

    private static IMistType Plain(IMistType type, TypeInterner interner)
    {
        return ConversionRelation.Unrefined(ConversionClassifier.Normalized(type, interner));
    }

    internal static ConversionEvidence DelegateVariance(IFunctionType source, IFunctionType target, Func<IMistType, IMistType, bool> converts)
    {
        return ConversionEvidence.PossibleIf(ConversionReason.Variance,
            source.ParameterTypes.Count == target.ParameterTypes.Count
            && source.ParameterTypes.Zip(target.ParameterTypes).All(pair => converts(pair.Second, pair.First))
            && converts(source.ReturnType, target.ReturnType));
    }

    internal static ConversionEvidence Constant(Expression value, IMistType target)
    {
        if(ConstantConversion.IntegerConstant(value) is { } constant)
        {
            return ConstantConversion.Fits(constant, value.Type, target)
                ? ConversionEvidence.Proven(ConversionReason.Constant)
                : ConversionEvidence.PossibleIf(ConversionReason.Constant, constant == 0 && EnumClosings.Declared(target) is not null);
        }

        if(IntegralConstant.Fold(value) is { } folded && ConstantConversion.Fits(folded, value.Type, target))
        {
            return ConversionEvidence.Proven(ConversionReason.MethodOverloadingRequirement3_7);
        }

        return ConversionEvidence.PossibleIf(ConversionReason.Constant, IntegralConstant.IsIntegral(value.Type)
            && (EnumClosings.Declared(target) is not null || IntegralConstant.IsIntegral(target)) && MayBeConstant(value));
    }

    private static bool MayBeConstant(Expression value)
    {
        return value switch
        {
            LiteralExpression => true,
            DefaultExpression => IntegralConstant.IsIntegral(value.Type),
            ImplicitConversionExpression conversion => IntegralConstant.IsIntegral(value.Type) && MayBeConstant(conversion.Operand),
            CloneExpression clone => MayBeConstant(clone.Source),
            ResultIdentityExpression identity => MayBeConstant(identity.Operand),
            UnaryExpression { OperatorKind: UnaryOperatorKind.Negate } negated => MayBeConstant(negated.Operand),
            BinaryExpression binary => MayBeConstant(binary.Left) && MayBeConstant(binary.Right),
            CastExpression { IsConditional: false } cast => (EnumClosings.Declared(cast.TargetType) is not null ? EmittedType.IsForeign(cast.TargetType) : IntegralConstant.IsIntegral(cast.TargetType)) && MayBeConstant(cast.Operand),
            MemberAccessExpression { IsConditional: false, Member: EnumMemberResult } => EmittedType.IsForeign(value.Type),
            FieldReferenceExpression { Field: var field } => EmittedType.IsForeign(field.DeclaringType) && field.Initializer is LiteralExpression,
            MemberAccessExpression { Member: FieldResult { Field: var field } } => EmittedType.IsForeign(field.DeclaringType) && field.Initializer is LiteralExpression,
            _ => false,
        };
    }
}