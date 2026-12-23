using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

/// <summary>
/// A value bound at a position with a target type, wrapped in the implicit conversion Mist selects for it.
/// Recorded rather than left to the emitted C#, which resolves user-defined conversions by rules Mist does
/// not share: it refuses a signed parameter over an unsigned one as ambiguous, picks the most encompassing
/// result where Mist ties, and cannot apply a declared operator beside a lossless step it spells as a second
/// one.
/// </summary>
internal static class ImplicitConversions
{
    public static Expression At(
        Expression value, IMistType? target, TypeInterner interner, (Scope Scope, BuilderContext Context)? site = null)
    {
        return At(value, target, interner, site, losslessOnly: false);
    }

    private static Expression At(
        Expression value, IMistType? target, TypeInterner interner, (Scope Scope, BuilderContext Context)? site, bool losslessOnly)
    {
        if(target is null || value is SpreadExpression)
        {
            return value;
        }

        if(!ConversionRelation.IsIdentity(value.Type, target) && ResultTypes.Of(target)?.Construct(value, interner, site) is { } result)
        {
            return result;
        }

        var called = CastOperatorSelection.Implicit(value, target, interner, intrinsicOnly: losslessOnly);
        if(called.Count != 0)
        {
            return Apply(value, target, interner, site, called);
        }

        return value is TupleLiteralExpression tuple ? AtTupleElements(tuple, target, interner, site, losslessOnly: losslessOnly) : value;
    }

    internal static Expression Apply(
        Expression value, IMistType target, TypeInterner interner,
        (Scope Scope, BuilderContext Context)? site, IReadOnlyList<ConversionFunction> called)
    {
        if(called is [var actual])
        {
            if(site is { } bound)
            {
                bound.Context.ProgramModel.ConstructorConstraintClosures.RecordCallable(actual.Operator, actual.Closing, value.Node, bound.Scope);
            }

            if(value is TupleLiteralExpression literal)
            {
                value = AtTupleElements(literal, actual.Parameter, interner, site, losslessOnly: true);
            }
        }

        return new ImplicitConversionExpression(value.Node, value, target, called);
    }

    internal static TupleLiteralExpression AtTupleElements(
        TupleLiteralExpression tuple, IMistType target, TypeInterner interner,
        (Scope Scope, BuilderContext Context)? site, IMistType? constituent = null, bool losslessOnly = false)
    {
        if(tuple.UnionEntry is { } entry && ConversionRelation.IsIdentity(entry.Target, target))
        {
            return tuple;
        }

        var direct = TupleLiteralConversion.Slots(tuple, target, interner);
        constituent ??= direct is null && ConversionClassifier.Normalized(target, interner) is UnionType
            && (!ConversionClassifier.IsImplicit(tuple.Type, target, interner) || ConversionClassifier.ConvertsByRefinement(tuple.Type, target, interner))
            ? (losslessOnly ? CastOperatorSelection.LosslessTupleTarget(tuple, target, interner) : TupleLiteralConversion.Target(tuple, target, interner))
            : null;
        var slots = direct ?? (constituent is null ? null : TupleLiteralConversion.Slots(tuple, constituent, interner));

        if(slots is null)
        {
            return tuple;
        }

        var elements = tuple.IsTargetTyped && direct is not null
            ? tuple.Elements
            : tuple.Elements.Select((element, i) => At(element, slots[i], interner, site, losslessOnly)).ToArray();
        var type = interner.GetOrCreateTupleType(
            [.. elements.Select((element, i) => TupleLiteralSlots.ElementType(element, slots[i], interner))]);

        return new TupleLiteralExpression(tuple.Node, elements, tuple.ElementNames, type)
        {
            IsTargetTyped = tuple.IsTargetTyped,
            ContextualSlots = slots,
            UnionEntry = constituent is null ? null : (target, constituent),
        };
    }

    public static Expression DeclaredAt(
        Expression value, IMistType target, TypeInterner interner, (Scope Scope, BuilderContext Context) site)
    {
        return At(value, target, interner, site) is ImplicitConversionExpression { Operator.Modifiers.IsIntrinsic: false } converted ? converted : value;
    }

    public static IReadOnlyList<Expression> AtParameters(
        IReadOnlyList<Expression> arguments, Method? method, IReadOnlyList<IMistType>? parameterTypes, TypeInterner interner,
        (Scope Scope, BuilderContext Context)? site = null)
    {
        if(parameterTypes is null)
        {
            return arguments;
        }

        if(method is null || ValuePack.FlattenedSlot(method.ParametersList) is not { } flattened)
        {
            return [.. arguments.Select((argument, i) =>
                i < parameterTypes.Count
                    ? AtParameter(argument, method?.ParametersList.ElementAtOrDefault(i), parameterTypes[i], interner, site)
                    : argument)];
        }

        if(flattened >= parameterTypes.Count || ParamsCollection.ElementOf(parameterTypes[flattened]) is not { } element)
        {
            return arguments;
        }

        var parameters = method.ParametersList;
        var expanded = arguments.Count != parameters.Count || !ParamsCollection.IsHandedWhole(arguments[flattened].Type);

        return [.. arguments.Select((argument, i) =>
        {
            var slot = ValuePack.SlotOf(parameters, arguments.Count, i);

            return slot >= parameterTypes.Count ? argument
                : AtParameter(argument, parameters[slot], slot == flattened && expanded ? element : parameterTypes[slot],
                    interner, site);
        })];
    }

    private static Expression AtParameter(
        Expression argument, Parameter? parameter, IMistType target, TypeInterner interner,
        (Scope Scope, BuilderContext Context)? site)
    {
        return parameter?.Modifier.RequiresStorageIdentity == true
            ? argument : At(argument, target, interner, site);
    }
}