using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

/// <summary>
/// The element types of a tuple literal written where a tuple is expected. An element that converts to the
/// expected element only up to its dependent slots is typed with the expected element, so the literal is a
/// value of the tuple it initializes. Stage 5 proves each changed slot as it proves an initializer,
/// skipping slots the target leaves unknown (runtime-dependent-values Requirement 2). Only a literal does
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

    /// <summary>
    /// A tuple literal written as an element meets the expected element as a literal written there would, so a
    /// literal nested under a union's tuple, which binds with no target, is typed by that tuple's element too.
    /// </summary>
    public static Expression Entering(Expression element, IMistType? expected, TypeInterner interner,
        TypeSubstitution? substitution = null)
    {
        if(element is SwitchExpression switched && expected is not null)
        {
            var results = switched.Arms.Select(arm => Entering(arm.Result, expected, interner, substitution)).ToList();
            var closesTarget = substitution is not null && !ReferenceEquals(switched.Type, expected)
                && ReferenceEquals(substitution.Apply(switched.Type, interner), expected);
            return !closesTarget && results.SequenceEqual(switched.Arms.Select(arm => arm.Result))
                ? switched
                : new SwitchExpression(switched.Node, switched.Scrutinee,
                    [.. switched.Arms.Zip(results, (arm, result) => new SwitchArm(arm.Node, arm.Pattern, arm.Guard, result))], expected);
        }

        if(element is not TupleLiteralExpression literal || Expected(expected, literal.Elements.Count, interner) is not { } inner)
        {
            return element;
        }

        var elements = literal.Elements.Select((each, i) => Entering(each, inner[i], interner, substitution)).ToList();
        var type = interner.GetOrCreateTupleType([.. elements.Select((each, i) => ElementType(each, inner[i], interner))]);

        return ReferenceEquals(type, literal.Type) && elements.SequenceEqual(literal.Elements)
            ? literal
            : new TupleLiteralExpression(literal.Node, elements, literal.ElementNames, type)
            {
                IsTargetTyped = literal.IsTargetTyped,
                ContextualSlots = literal.ContextualSlots,
                UnionEntry = literal.UnionEntry,
            };
    }

    public static IMistType ElementType(Expression element, IMistType? expected, TypeInterner interner)
    {
        return expected is not null
            && !ConversionRelation.IsIdentity(element.Type, expected)
            && !ConversionRelation.IsWithin(element.Type, expected)
            && ConversionClassifier.IsImplicit(element.Type, expected, interner)
            && (SlotIdentity.Owes(element, expected)
                || ConversionClassifier.AgreesUpToUnknownValues(
                    ConversionClassifier.Normalized(element.Type, interner),
                    ConversionClassifier.Normalized(expected, interner)))
                ? expected
                : element.Type;
    }
}