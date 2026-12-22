using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

/// <summary>
/// What C# sees of a Mist type once it is emitted, where that differs from what Mist sees: an optional reference
/// is the reference itself, an enum Mist declares is a class, and a construction closed with <c>unknown</c> is
/// <c>dynamic</c>. A question about C#'s choice has to be asked of these.
/// </summary>
internal static class EmittedType
{
    private const string ClrRootName = "System.Object";

    public static bool IsSame(IMistType left, IMistType right, TypeInterner interner)
    {
        left = Stored(left, interner);
        right = Stored(right, interner);

        if(ReferenceEquals(left, right) || ConversionRelation.IsIdentity(left, right) || (IsRoot(left) && IsRoot(right)))
        {
            return true;
        }

        return (left, right) switch
        {
            (ITupleType first, ITupleType second) => areSame(first.ElementTypes, second.ElementTypes),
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
            EnumType => IsForeign(type),
            Newtype { SourceType: { } source } => source is ConcreteType { IsIntrinsic: true } || IsValue(source),
            StructType or ITupleType => true,
            _ => IsPrimitive(type) && type.FullyQualifiedName != WellKnownTypes.String.FullyQualifiedName,
        };
    }

    public static bool IsDynamic(IMistType type)
    {
        return ConversionRelation.Unrefined(type) is ConstructedType { Definition: not AbstractType } constructed
            && !WellKnownTypes.HasErasedLength(constructed.Definition) && !TaskResult.IsTask(constructed)
            && constructed.TypeArguments.Any(HoldsUnknown);
    }

    public static bool IsDynamic(Expression value)
    {
        return IsDynamic(value.Type) || value switch
        {
            MemberAccessExpression access => IsDynamic(access.Receiver),
            IndexExpression index => IsDynamic(index.Receiver),
            InvocationExpression call => IsDynamic(call.Receiver),
            CloneExpression clone => IsDynamic(clone.Source),
            _ => false,
        };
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
            ConstructedType constructed => constructed.TypeArguments.Any(HoldsUnknown),
            UnionType union => union.Constituents.Any(HoldsUnknown),
            ITupleType tuple => tuple.ElementTypes.Any(HoldsUnknown),
            IFunctionType function => function.ParameterTypes.Append(function.ReturnType).Any(HoldsUnknown),
            _ => false,
        };
    }

    private static bool IsRoot(IMistType type)
    {
        return type is UnknownType || type.FullyQualifiedName == ClrRootName;
    }

    private static IMistType Stored(IMistType type, TypeInterner interner)
    {
        type = ConversionRelation.Unrefined(ConversionClassifier.Normalized(type, interner));

        return OptionalUnion.InnerType(type) is { } inner && !IsValue(ConversionClassifier.Normalized(inner, interner)) ? Stored(inner, interner) : type;
    }
}