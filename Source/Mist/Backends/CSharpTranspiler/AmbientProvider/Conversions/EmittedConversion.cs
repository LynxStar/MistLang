using Mist.ProgramAnalysis;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.AmbientProvider.Conversions;

internal static class EmittedConversion
{
    public static ConversionEvidence BetweenTargets(IMistType from, IMistType to, TypeInterner interner)
    {
        return ProvesTarget(from, to, interner)
            ? ConversionEvidence.Proven(ConversionReason.Assignable)
            : BeyondMist(from, to, interner, throughOperator: true);
    }

    public static bool SameTarget(IMistType left, IMistType right, TypeInterner interner)
    {
        return EmittedType.IsSame(left, right, interner)
            || (ProvesTarget(left, right, interner) && ProvesTarget(right, left, interner));
    }

    public static bool SameTargets(IReadOnlyList<IMistType> left, IReadOnlyList<IMistType> right, TypeInterner interner)
    {
        return left.Count == right.Count && left.Zip(right).All(pair => SameTarget(pair.First, pair.Second, interner));
    }

    private static bool ProvesTarget(IMistType from, IMistType to, TypeInterner interner)
    {
        from = Plain(from, interner);
        to = Plain(to, interner);

        return ConversionClassifier.IsImplicit(from, to, interner)
            || (LiteralBinder.ArrayElementType(from) is { } fromElement && LiteralBinder.ArrayElementType(to) is { } toElement
                && ProvesTarget(fromElement, toElement, interner))
            || (EmittedType.Elements(from) is { } fromElements && EmittedType.Elements(to) is { } toElements
                && fromElements.Count == toElements.Count
                && fromElements.Zip(toElements).All(pair => ProvesTarget(pair.First, pair.Second, interner)));
    }

    public static ConversionEvidence BeyondMist(Expression value, IMistType target, TypeInterner interner)
    {
        if(EmittedType.IsDynamic(value, interner))
        {
            return ConversionEvidence.Possible(ConversionReason.Dynamic);
        }

        var conversion = BeyondMist(value.Type, target, interner, throughOperator: true);
        if(conversion.CanPass)
        {
            return conversion;
        }

        if(MayFoldInto(value, target, interner))
        {
            return ConversionEvidence.Possible(ConversionReason.Constant);
        }

        return Operators(value.Type, target, interner).Any(function =>
            ConstantConversion.Fits(value, function.Parameter) || MayFoldInto(value, function.Parameter, interner))
                ? ConversionEvidence.Possible(ConversionReason.Operator)
                : conversion;
    }

    private static IMistType Plain(IMistType type, TypeInterner interner)
    {
        return ConversionRelation.Unrefined(ConversionClassifier.Normalized(type, interner));
    }

    private static ConversionEvidence BeyondMist(IMistType from, IMistType to, TypeInterner interner, bool throughOperator)
    {
        from = Plain(from, interner);
        to = Plain(to, interner);

        if(EmittedType.IsSame(from, to, interner))
        {
            return ConversionEvidence.Possible(ConversionReason.Identity);
        }

        if(EmittedType.IsDynamic(from) || EmittedType.IsDynamic(to))
        {
            return ConversionEvidence.Possible(ConversionReason.Dynamic);
        }

        if(to.FullyQualifiedName == "System.ValueType" && EmittedType.IsValue(from))
        {
            return ConversionEvidence.Possible(ConversionReason.Boxing);
        }

        if(throughOperator && (Operators(from, to, interner).Any(function => Converts(from, function.Parameter, interner))
            || (EnumClosings.Underlying(from) is { } underlying && !EmittedType.IsForeign(from) && Converts(underlying, to, interner))))
        {
            return ConversionEvidence.Possible(ConversionReason.Operator);
        }

        if(from is TypeParameter parameter && Bounds(parameter).Any(bound => Converts(bound, to, interner, throughOperator)))
        {
            return ConversionEvidence.Possible(ConversionReason.TypeConstraint);
        }

        if(from is ConstructedType && EmittedType.NullableValue(from) is { } value)
        {
            return ConversionEvidence.PossibleIf(ConversionReason.Nullable, Converts(value, to, interner, throughOperator));
        }

        if(to is ConstructedType && EmittedType.NullableValue(to) is { } slot)
        {
            return ConversionEvidence.PossibleIf(ConversionReason.Nullable, Converts(from, slot, interner, throughOperator));
        }

        if(from is UnionType source)
        {
            return ConversionEvidence.PossibleIf(ConversionReason.Union, source.Constituents.All(part => OptionalUnion.IsVoid(part) || Converts(part, to, interner, throughOperator)));
        }

        if(to is UnionType union)
        {
            return ConversionEvidence.PossibleIf(ConversionReason.Union, union.Constituents.Any(part => !OptionalUnion.IsVoid(part) && BeyondMist(from, part, interner, throughOperator).CanPass));
        }

        if(EmittedType.Elements(from) is { } fromElements && EmittedType.Elements(to) is { } toElements)
        {
            return ConversionEvidence.PossibleIf(ConversionReason.Parts, fromElements.Count == toElements.Count
                && fromElements.Zip(toElements).All(pair => Converts(pair.First, pair.Second, interner, throughOperator)));
        }

        if(DelegateShape.Of(from) is { } fromShape && DelegateShape.Of(to) is { } toShape)
        {
            return DelegateVariance(fromShape, toShape, (source, target) => ConvertsReference(source, target, interner));
        }

        if(LiteralBinder.ArrayElementType(to) is { } toElement)
        {
            return ConversionEvidence.PossibleIf(ConversionReason.Variance, LiteralBinder.ArrayElementType(from) is { } fromElement && ConvertsReference(fromElement, toElement, interner));
        }

        if(EmittedType.IsPrimitive(to))
        {
            return ConversionEvidence.PossibleIf(ConversionReason.Numeric, from.FullyQualifiedName is "System.IntPtr" or "System.UIntPtr");
        }

        if(to.FullyQualifiedName == WellKnownTypes.Regex.FullyQualifiedName || from.FullyQualifiedName == "System.Object" || (RefStructs.Is(from) && !RefStructs.Is(to)))
        {
            return ConversionEvidence.Impossible();
        }

        if(EmittedType.IsForeign(to) && EmittedType.IsForeign(from) && from is not TypeParameter)
        {
            return ConversionEvidence.PossibleIf(ConversionReason.ForeignType, MayReachBetweenForeign(from, to, interner));
        }

        if(EmittedType.IsForeign(to) && (from is IFunctionType
            || ((from is ITupleType || EnumClosings.Declared(from) is not null) && EmittedType.Definition(to) is AbstractType)))
        {
            return ConversionEvidence.Possible(ConversionReason.ForeignType);
        }

        return ConversionEvidence.PossibleIf(ConversionReason.Reference,
            ConversionRelation.Bases(from).Any(wider => BeyondMist(wider, to, interner, throughOperator: false).CanPass));
    }

    internal static ConversionEvidence DelegateVariance(IFunctionType source, IFunctionType target, Func<IMistType, IMistType, bool> converts)
    {
        return ConversionEvidence.PossibleIf(ConversionReason.Variance,
            source.ParameterTypes.Count == target.ParameterTypes.Count
            && source.ParameterTypes.Zip(target.ParameterTypes).All(pair => converts(pair.Second, pair.First))
            && converts(source.ReturnType, target.ReturnType));
    }

    private static HashSet<IMistType> Bounds(TypeParameter parameter)
    {
        var bounds = new HashSet<IMistType>(ReferenceEqualityComparer.Instance);
        var pending = new Queue<TypeParameter>([parameter]);

        while(pending.TryDequeue(out var current))
        {
            foreach(var constraint in current.ConstraintsList.OfType<TypeConstraint>())
            {
                if(bounds.Add(constraint.ConstraintType) && constraint.ConstraintType is TypeParameter outer)
                {
                    pending.Enqueue(outer);
                }
            }
        }

        _ = bounds.RemoveWhere(bound => bound is TypeParameter);
        return bounds;
    }

    private static bool MayReachBetweenForeign(IMistType from, IMistType to, TypeInterner interner)
    {
        if(LiteralBinder.ArrayElementType(from) is { } element && to is ConstructedType { TypeArguments: [var argument] })
        {
            return ConvertsReference(element, argument, interner);
        }

        if(from is ConstructedType source && to is ConstructedType target && ConversionRelation.IsIdentity(source.Definition, target.Definition))
        {
            return (TaskResult.Of(target) is { } result && OptionalUnion.IsVoid(result))
                || (target.Definition is AbstractType && source.TypeArguments.Zip(target.TypeArguments).All(pair =>
                    Converts(pair.First, pair.Second, interner) || Converts(pair.Second, pair.First, interner)));
        }

        return true;
    }

    private static bool Converts(IMistType from, IMistType to, TypeInterner interner, bool throughOperator = false)
    {
        var known = throughOperator ? ConversionClassifier.Classify(from, to, interner) : ConversionClassifier.ClassifyBuiltInCast(from, to, interner);

        return known is ConversionKind.Identity or ConversionKind.Implicit || BeyondMist(from, to, interner, throughOperator).CanPass;
    }

    private static IEnumerable<ConversionFunction> Operators(IMistType from, IMistType to, TypeInterner interner)
    {
        to = Plain(to, interner);

        return to is UnionType union
            ? union.Constituents.SelectMany(part => Operators(from, part, interner))
            : ConversionRelation.DeclaredOn(Plain(from, interner))
                .Concat(ConversionRelation.DeclaredOn(to))
                .Where(function => function.Operator.IsImplicit && Converts(function.Result, to, interner));
    }

    private static bool ConvertsReference(IMistType from, IMistType to, TypeInterner interner)
    {
        return EmittedType.IsSame(from, to, interner)
            || (!EmittedType.IsValue(from) && !EmittedType.IsValue(to) && ResultTypes.Of(to) is null && Converts(from, to, interner));
    }

    /// <summary>
    /// C# gives a constant expression the conversions a literal has, and folds what
    /// <see cref="ConstantConversion"/> reads as an operation. A constant that relation does read is proven either
    /// way, except that a zero also converts to any enum.
    /// </summary>
    private static bool MayFoldInto(Expression value, IMistType target, TypeInterner interner)
    {
        target = Plain(target, interner);

        if(target is UnionType union)
        {
            return union.Constituents.Any(part => MayFoldInto(value, part, interner));
        }

        return Constant(value, target).Certainty == ConversionCertainty.Possible;
    }

    internal static ConversionEvidence Constant(Expression value, IMistType target)
    {
        if(ConstantConversion.IntegerConstant(value) is { } constant)
        {
            return ConstantConversion.Fits(constant, value.Type, target)
                ? ConversionEvidence.Proven(ConversionReason.Constant)
                : ConversionEvidence.PossibleIf(ConversionReason.Constant, constant == 0 && EnumClosings.Declared(target) is not null);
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