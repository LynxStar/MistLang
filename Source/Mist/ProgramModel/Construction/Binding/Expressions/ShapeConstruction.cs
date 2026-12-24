using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

/// <summary>
/// Whether <c>new</c> may name an alias of a tuple or a union, which declare no constructor. Admitted are the forms
/// C#'s own representation constructs: a union or an optional of a value from nothing, an optional or a one-element tuple
/// from what C# may convert to the value it holds, and whatever a closing of a type parameter or a pack still decides.
/// </summary>
internal static class ShapeConstruction
{
    public static bool Admits(IMistType type, IReadOnlyList<Expression> arguments, TypeInterner interner)
    {
        return ConversionRelation.Unrefined(type) switch
        {
            ITupleType tuple when tuple.ElementTypes.Any(element => element is ErrorType) => true,
            ITupleType { ElementTypes: [not SpreadType and var only] } => Holds(only, arguments, interner),
            ITupleType tuple => tuple.ElementTypes.Count(element => element is not SpreadType) < 2,
            UnionType union when union.Constituents.Any(IsUndecided) => true,
            UnionType union when OptionalUnion.InnerType(union) is { } present => !StandardConversion.IsReference(present) && Holds(present, arguments, interner),
            UnionType => arguments.Count == 0,
            _ => true,
        };
    }

    private static bool IsUndecided(IMistType constituent)
    {
        return ConversionRelation.Unrefined(constituent) is TypeParameter or ErrorType or NotProjectedType;
    }

    private static bool Holds(IMistType value, IReadOnlyList<Expression> arguments, TypeInterner interner)
    {
        return arguments.Count == 0
            || (arguments is [var only] && MayConvert(only, ConversionRelation.Unrefined(value), interner));
    }

    private static bool MayConvert(Expression argument, IMistType held, TypeInterner interner)
    {
        return PriorFailure.Of(argument)
            || Assignability.Judge(argument, held, interner) is null
            || (!IsOutOfRange(argument, held) && !MayBeAbsent(argument, interner) && TypeParameterConstruction.MayTake(argument, held, interner));
    }

    private static bool IsOutOfRange(Expression argument, IMistType held)
    {
        return IntegralConstant.IsIntegral(held) && IntegralConstant.Fold(argument) is { } constant && !IntegralConstant.Fits(constant, held);
    }

    private static bool MayBeAbsent(Expression argument, TypeInterner interner)
    {
        return OptionalUnion.InnerType(ConversionRelation.Unrefined(argument.Type)) is { } present
            && EmittedType.IsValue(present)
            && !EmittedType.IsDynamic(argument, interner);
    }
}