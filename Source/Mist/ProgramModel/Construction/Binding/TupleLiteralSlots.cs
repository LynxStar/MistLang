using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

/// <summary>
/// The element types of a tuple literal written where a tuple is expected. An element that converts to the
/// expected element only up to its dependent slots is typed with the expected element, so the literal is a
/// value of the tuple it initializes, and Stage 5 proves that element against it as it proves an initializer
/// (runtime-dependent-values Requirement 2.1). Every other element keeps its own type. Only a literal does
/// this: its elements are copied into a new tuple, so no alias holds the element at its own closing, while a
/// tuple value's elements are left to the tuple conversion.
/// </summary>
internal static class TupleLiteralSlots
{
    public static IReadOnlyList<IMistType>? Expected(IMistType? target, int arity, TypeInterner interner)
    {
        if(target is null)
        {
            return null;
        }

        var tuples = (ConversionClassifier.Normalized(target, interner) is UnionType union ? union.Constituents : [target])
            .Select(constituent => ConversionClassifier.Normalized(constituent, interner))
            .OfType<ITupleType>()
            .Where(tuple => tuple.ElementTypes.Count == arity)
            .ToList();

        return tuples is [var only] ? only.ElementTypes : null;
    }

    public static IMistType ElementType(Expression element, IMistType? expected, TypeInterner interner)
    {
        return expected is not null
            && !ConversionRelation.IsIdentity(element.Type, expected)
            && !ConversionRelation.IsWithin(element.Type, expected)
            && ConversionClassifier.IsImplicit(element.Type, expected, interner)
            && SlotIdentity.Owes(element, expected)
                ? expected
                : element.Type;
    }
}