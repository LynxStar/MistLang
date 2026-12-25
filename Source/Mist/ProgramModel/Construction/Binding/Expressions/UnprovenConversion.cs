using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

/// <summary>
/// Whether C# may convert where Mist knows no conversion: a folded constant, two spellings of one emitted type, a
/// variant or covariant reference conversion, a boxing, an interface a CLR type implements that its Mist
/// declaration leaves out, or a declared implicit operator reached or left through one of those. A true answer
/// proves nothing, so it may only stop Mist from deciding what C# has still to judge.
/// </summary>
internal static class UnprovenConversion
{
    public static bool MayExist(Expression value, IMistType target, TypeInterner interner)
    {
        return EmittedType.IsDynamic(value, interner) || MayExist(value.Type, target, interner) || MayFoldInto(value, target, interner)
            || Operators(value.Type, target, interner).Any(function =>
                ConstantConversion.Fits(value, function.Parameter) || MayFoldInto(value, function.Parameter, interner));
    }

    public static bool MayExist(IMistType from, IMistType to, TypeInterner interner)
    {
        return MayExist(from, to, interner, throughOperator: true);
    }

    private static bool MayExist(IMistType from, IMistType to, TypeInterner interner, bool throughOperator)
    {
        from = ConversionRelation.Unrefined(ConversionClassifier.Normalized(from, interner));
        to = ConversionRelation.Unrefined(ConversionClassifier.Normalized(to, interner));

        if(EmittedType.IsSame(from, to, interner) || EmittedType.IsDynamic(from) || EmittedType.IsDynamic(to)
            || (to.FullyQualifiedName == "System.ValueType" && EmittedType.IsValue(from)))
        {
            return true;
        }

        if(throughOperator && (Operators(from, to, interner).Any(function => Converts(from, function.Parameter, interner))
            || (EnumClosings.Underlying(from) is { } underlying && !EmittedType.IsForeign(from) && Converts(underlying, to, interner))))
        {
            return true;
        }

        if(from is TypeParameter parameter && Bounds(parameter).Any(bound => Converts(bound, to, interner, throughOperator)))
        {
            return true;
        }

        if(from is ConstructedType && EmittedType.NullableValue(from) is { } value)
        {
            return Converts(value, to, interner, throughOperator);
        }

        if(to is ConstructedType && EmittedType.NullableValue(to) is { } slot)
        {
            return Converts(from, slot, interner, throughOperator);
        }

        if(from is UnionType source)
        {
            return source.Constituents.All(part => OptionalUnion.IsVoid(part) || Converts(part, to, interner, throughOperator));
        }

        if(to is UnionType union)
        {
            return union.Constituents.Any(part => !OptionalUnion.IsVoid(part) && MayExist(from, part, interner, throughOperator));
        }

        if(EmittedType.Elements(from) is { } fromElements && EmittedType.Elements(to) is { } toElements)
        {
            return fromElements.Count == toElements.Count
                && fromElements.Zip(toElements).All(pair => Converts(pair.First, pair.Second, interner, throughOperator));
        }

        if(DelegateShape.Of(from) is { } fromShape && DelegateShape.Of(to) is { } toShape)
        {
            return fromShape.ParameterTypes.Count == toShape.ParameterTypes.Count
                && fromShape.ParameterTypes.Zip(toShape.ParameterTypes).All(pair => ConvertsReference(pair.Second, pair.First, interner))
                && ConvertsReference(fromShape.ReturnType, toShape.ReturnType, interner);
        }

        if(LiteralBinder.ArrayElementType(to) is { } toElement)
        {
            return LiteralBinder.ArrayElementType(from) is { } fromElement && ConvertsReference(fromElement, toElement, interner);
        }

        if(EmittedType.IsPrimitive(to))
        {
            return from.FullyQualifiedName is "System.IntPtr" or "System.UIntPtr";
        }

        if(to.FullyQualifiedName == WellKnownTypes.Regex.FullyQualifiedName || from.FullyQualifiedName == "System.Object" || (RefStructs.Is(from) && !RefStructs.Is(to)))
        {
            return false;
        }

        if(EmittedType.IsForeign(to) && EmittedType.IsForeign(from) && from is not TypeParameter)
        {
            return MayReachBetweenForeign(from, to, interner);
        }

        return (EmittedType.IsForeign(to) && (from is IFunctionType || ((from is ITupleType || EnumClosings.Declared(from) is not null) && EmittedType.Definition(to) is AbstractType)))
            || ConversionRelation.Bases(from).Any(wider => MayExist(wider, to, interner, throughOperator: false));
    }

    internal static HashSet<IMistType> Bounds(TypeParameter parameter)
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

        return known is ConversionKind.Identity or ConversionKind.Implicit || MayExist(from, to, interner, throughOperator);
    }

    private static IEnumerable<ConversionFunction> Operators(IMistType from, IMistType to, TypeInterner interner)
    {
        to = ConversionRelation.Unrefined(ConversionClassifier.Normalized(to, interner));

        return to is UnionType union
            ? union.Constituents.SelectMany(part => Operators(from, part, interner))
            : ConversionRelation.DeclaredOn(ConversionRelation.Unrefined(ConversionClassifier.Normalized(from, interner)))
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
        target = ConversionRelation.Unrefined(ConversionClassifier.Normalized(target, interner));

        if(target is UnionType union)
        {
            return union.Constituents.Any(part => MayFoldInto(value, part, interner));
        }

        return ConstantConversion.IntegerConstant(value) is { } constant
            ? constant == 0 && EnumClosings.Declared(target) is not null
            : IntegralConstant.IsIntegral(value.Type) && (EnumClosings.Declared(target) is not null || IntegralConstant.IsIntegral(target)) && IsConstant(value);
    }

    private static bool IsConstant(Expression value)
    {
        return value switch
        {
            LiteralExpression => true,
            DefaultExpression => IntegralConstant.IsIntegral(value.Type),
            ImplicitConversionExpression conversion => IntegralConstant.IsIntegral(value.Type) && IsConstant(conversion.Operand),
            CloneExpression clone => IsConstant(clone.Source),
            ResultIdentityExpression identity => IsConstant(identity.Operand),
            UnaryExpression { OperatorKind: UnaryOperatorKind.Negate } negated => IsConstant(negated.Operand),
            BinaryExpression binary => IsConstant(binary.Left) && IsConstant(binary.Right),
            CastExpression { IsConditional: false } cast => (EnumClosings.Declared(cast.TargetType) is not null ? EmittedType.IsForeign(cast.TargetType) : IntegralConstant.IsIntegral(cast.TargetType)) && IsConstant(cast.Operand),
            MemberAccessExpression { IsConditional: false, Member: EnumMemberResult } => EmittedType.IsForeign(value.Type),
            FieldReferenceExpression { Field: var field } => EmittedType.IsForeign(field.DeclaringType) && field.Initializer is LiteralExpression,
            MemberAccessExpression { Member: FieldResult { Field: var field } } => EmittedType.IsForeign(field.DeclaringType) && field.Initializer is LiteralExpression,
            _ => false,
        };
    }
}