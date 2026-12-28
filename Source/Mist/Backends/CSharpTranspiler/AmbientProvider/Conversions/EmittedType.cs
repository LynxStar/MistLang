using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.AmbientProvider.Conversions;

/// <summary>
/// What C# sees of a Mist type once it is emitted, where that differs from what Mist sees: an optional reference
/// is the reference itself, and a construction closed with <c>unknown</c> is <c>dynamic</c>. A question about C#'s choice has to be asked of these.
/// </summary>
internal static class EmittedType
{
    private const string ClrRootName = "System.Object";

    public static bool IsSame(IMistType left, IMistType right, TypeInterner? interner)
    {
        if(left is LiftedType && right is LiftedType)
        {
            return ConversionRelation.IsIdentity(left, right);
        }

        left = Stored(left, interner);
        right = Stored(right, interner);

        if(ReferenceEquals(left, right) || ConversionRelation.IsIdentity(left, right) || (IsRoot(left) && IsRoot(right)))
        {
            return true;
        }

        if(NullableValue(left) is { } leftValue && NullableValue(right) is { } rightValue)
        {
            return IsSame(leftValue, rightValue, interner);
        }

        return (left, right) switch
        {
            _ when Elements(left) is { } first && Elements(right) is { } second => areSame(first, second),
            (UnionType first, UnionType second) => first.Constituents.Count == second.Constituents.Count
                && first.Constituents.All(part => second.Constituents.Any(other => IsSame(part, other, interner))),
            (ConstructedType first, ConstructedType second) => ConversionRelation.IsIdentity(first.Definition, second.Definition)
                && areSame(Carried(first), Carried(second)),
            (IFunctionType first, IFunctionType second) => IsSame(first.ReturnType, second.ReturnType, interner)
                && areSame(first.ParameterTypes, second.ParameterTypes),
            _ => false,
        };

        bool areSame(IReadOnlyList<IMistType> first, IReadOnlyList<IMistType> second)
        {
            return first.Count == second.Count && first.Zip(second).All(pair => IsSame(pair.First, pair.Second, interner));
        }
    }

    public static bool IsValue(IMistType type)
    {
        type = ConversionRelation.Unrefined(type);

        return Definition(type) switch
        {
            UnionType union => !OptionalUnion.IsOptional(union) || IsValue(OptionalUnion.InnerType(union)!),
            TypeParameter parameter => parameter.ConstraintsList.Exists(constraint =>
                constraint is KeywordConstraint { Kind: TypeParameterConstraintKind.Struct or TypeParameterConstraintKind.Stampable }),
            Newtype { SourceType: { } source } => source is ConcreteType { IsIntrinsic: true } || IsValue(source),
            StructType or EnumType or ITupleType => true,
            _ => IsPrimitive(type) && type.FullyQualifiedName != WellKnownTypes.String.FullyQualifiedName,
        };
    }

    public static bool IsDynamic(IMistType type)
    {
        type = ConversionRelation.Unrefined(type);

        return OptionalUnion.InnerType(type) is { } inner
            ? IsDynamic(inner)
            : type is ConstructedType { Definition: not AbstractType } constructed
                && !WellKnownTypes.HasErasedLength(constructed.Definition) && !TaskResult.IsTask(constructed)
                && HoldsUnknown(constructed);
    }

    public static bool IsDynamic(Expression value, TypeInterner interner)
    {
        return IsDynamic(ConversionClassifier.Normalized(value.Type, interner)) || value switch
        {
            MemberAccessExpression access => isDynamic(access.Receiver),
            ExtensionPropertyAccessExpression access => isDynamic(access.Receiver),
            IndexExpression index => isDynamic(index.Receiver) || isDynamic(index.Index),
            InvocationExpression call => isDynamic(call.Receiver) || call.Arguments.Any(isDynamic),
            CoalesceExpression coalesce => isDynamic(coalesce.Left) || isDynamic(coalesce.Right),
            SwitchExpression selection => selection.Arms.Any(arm => isDynamic(arm.Result)),
            AsyncExpression awaited => isDynamic(awaited.Operand),
            ImplicitConversionExpression conversion => isDynamic(conversion.Operand),
            CloneExpression clone => isDynamic(clone.Source),
            _ => false,
        };

        bool isDynamic(Expression part)
        {
            return IsDynamic(part, interner);
        }
    }

    public static IReadOnlyList<IMistType>? Elements(IMistType type)
    {
        return type switch
        {
            ITupleType tuple => tuple.ElementTypes,
            ConstructedType { TypeArguments: { Count: 8 } nested } when IsNamed(type, "System.ValueTuple")
                => [.. nested.Take(7), .. Elements(nested[7]) ?? [nested[7]]],
            ConstructedType { TypeArguments: var elements } when IsNamed(type, "System.ValueTuple") => elements,
            _ => null,
        };
    }

    public static IReadOnlyList<IMistType>? Slots(TupleLiteralExpression literal, IMistType target, TypeInterner interner)
    {
        return TupleLiteralConversion.Slots(literal, target, interner)
            ?? (ConversionClassifier.Normalized(target, interner) is ConstructedType written && Elements(written) is { } slots
                && slots.Count == literal.Elements.Count ? slots : null);
    }

    public static IMistType? NullableValue(IMistType type)
    {
        return OptionalUnion.InnerType(type)
            ?? (type is ConstructedType { TypeArguments: [var value] } && IsNamed(type, "System.Nullable") ? value : null);
    }

    public static bool IsForeign(IMistType? type)
    {
        return Definition(type) is MistType { Assembly.Kind: MistAssemblyKind.Ambient or MistAssemblyKind.Standard };
    }

    public static bool IsPrimitive(IMistType type)
    {
        return IntegralConstant.IsIntegral(type) || ConversionRelation.WidensNumerically(type.FullyQualifiedName, WellKnownTypes.Double.FullyQualifiedName)
            || new[] { WellKnownTypes.Double, WellKnownTypes.Decimal, WellKnownTypes.Boolean, WellKnownTypes.String, WellKnownTypes.Void }
                .Any(primitive => primitive.FullyQualifiedName == type.FullyQualifiedName);
    }

    public static IMistType? Definition(IMistType? type)
    {
        return type is ConstructedType constructed ? constructed.Definition : type;
    }

    private static IReadOnlyList<IMistType> Carried(ConstructedType type)
    {
        return WellKnownTypes.HasErasedLength(type.Definition) ? [.. type.TypeArguments.Take(1)] : type.TypeArguments;
    }

    private static bool HoldsUnknown(IMistType type)
    {
        return type switch
        {
            UnknownType => true,
            ConstructedType constructed => constructed.TypeArguments.Any(HoldsUnknown)
                || (constructed.Enclosing is { } enclosing && HoldsUnknown(enclosing)),
            UnionType union => union.Constituents.Any(HoldsUnknown),
            ITupleType tuple => tuple.ElementTypes.Any(HoldsUnknown),
            IFunctionType function => function.ParameterTypes.Append(function.ReturnType).Any(HoldsUnknown),
            _ => false,
        };
    }

    private static bool IsNamed(IMistType type, string name)
    {
        return Definition(type) is { } definition && MistType.StripArity(definition.FullyQualifiedName) == name;
    }

    public static bool IsRoot(IMistType type)
    {
        return type is UnknownType || type.FullyQualifiedName == ClrRootName;
    }

    public static IMistType Stored(IMistType type, TypeInterner? interner)
    {
        type = ConversionRelation.Unrefined(ConversionClassifier.Normalized(type, interner));

        return OptionalUnion.InnerType(type) is { } inner && !IsValue(ConversionClassifier.Normalized(inner, interner)) ? Stored(inner, interner) : type;
    }
}