using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

/// <summary>
/// The arguments of an overloaded call where a numbered element past an open pack takes part. The call has to bind with
/// the element open, as every body does, and only then is chosen by the types the closings give it, wherever in an argument
/// they stand. An argument keeps its open form where that choice is the same. Where one tree serves closings that
/// choose differently, or an element's type is not known, the call is refused.
/// </summary>
internal static class PositionArguments
{
    public static bool IsChosenHere(IEnumerable<MemberModifiers> candidates)
    {
        return candidates.Any(candidate => candidate is not ({ IsClrProjected: true } or { IsIntrinsic: true }));
    }

    public static Expression Choose(Expression argument, BindingContext ctx, BuilderContext context, Func<Expression, object?> select)
    {
        return Choose([argument], [false], ctx, context, tried => select(tried[0]))[0];
    }

    public static IReadOnlyList<Expression> Choose(
        IReadOnlyList<Expression> arguments, IReadOnlyList<bool> writtenRef, BindingContext ctx, BuilderContext context,
        Func<IReadOnlyList<Expression>, object?> select)
    {
        if(context.TupleReads.Current is not { } reads)
        {
            return arguments;
        }

        var readings = ctx.LambdaReadings;
        var lambdas = arguments.SelectMany(Lambdas).ToList();
        if(lambdas.Count == 0 && !arguments.Where((argument, index) => !writtenRef[index] && Mentions(argument.Type)).Any())
        {
            return arguments;
        }

        if(answer(null) is not { } open)
        {
            return arguments;
        }

        var chosen = answer(reads.Read);
        if(chosen is not null && !readings.IsTrying && reads.IsPartial && reads.Judged.Any(disagrees))
        {
            var typed = given(reads.Read);
            var index = Math.Max(typed.FindIndex(argument => Mentions(argument.Type)), 0);
            var position = Positions(typed[index].Type).FirstOrDefault() ?? reads.Partial.First();
            context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.PackElementOfUnknownType, arguments[index].Node, null, new NameValue(position.Name),
                new NameValue(position.Shape.ElementTypes.OfType<SpreadType>().First().Operand.Name));
        }

        if(!ReferenceEquals(open, chosen))
        {
            return given(reads.Read);
        }

        _ = given(null);
        return [.. arguments.Select((argument, index) => argument.Type is TuplePositionType && !writtenRef[index] ? Typed(argument, reads.Read, ctx, context) : argument)];

        List<Expression> given(Func<TuplePositionType, IMistType>? read)
        {
            lambdas.ForEach(lambda => readings.TypeResult(lambda, read));
            return [.. arguments.Select((argument, index) => read is null || writtenRef[index] ? argument : Typed(argument, read, ctx, context))];
        }

        object? answer(Func<TuplePositionType, IMistType>? read)
        {
            object? selected = null;
            context.Diagnostics.Withhold(() => selected = context.ProgramModel.Discarding(() => select(given(read)))).Discard();
            return selected;
        }

        bool disagrees(TypeSubstitution closing)
        {
            var isKnown = true;
            var other = answer(position =>
            {
                var element = reads.ElementIn(closing, position);
                isKnown &= element is not null;
                return element ?? position;
            });
            return !isKnown || !ReferenceEquals(other, chosen);
        }
    }

    public static Expression Typed(Expression value, Func<TuplePositionType, IMistType> read, BindingContext ctx, BuilderContext context)
    {
        switch(value)
        {
            case SpreadExpression:
                return value;

            case UnboundLambdaExpression lambda:
                return Mentions(lambda.Type) ? new UnboundLambdaExpression(lambda.Lambda, TypeOf(lambda.Type, read, context)) : lambda;

            case TupleLiteralExpression { IsTargetTyped: false } tuple:
                var parts = tuple.Elements.Select(element => Typed(element, read, ctx, context)).ToList();
                return parts.SequenceEqual(tuple.Elements) ? tuple : LiteralBinder.Tuple(tuple.Node, parts, tuple.ElementNames, isTargetTyped: false, ctx, context);

            case ArrayLiteralExpression { IsTargetTyped: false } array:
                var elements = array.Elements.Select(element => Typed(element, read, ctx, context)).ToList();
                return elements.SequenceEqual(array.Elements) ? array : LiteralBinder.UntargetedArray(array.Node, elements, mayLackType: true, ctx, context);

            default:
                return Mentions(value.Type) && TypeOf(value.Type, read, context) is var type && !Mentions(type)
                    ? new ImplicitConversionExpression(value.Node, value, type, [])
                    : value;
        }
    }

    public static bool Mentions(IMistType type)
    {
        return Positions(type).Any();
    }

    private static IEnumerable<TuplePositionType> Positions(IMistType type)
    {
        return TypeParameterOccurrences.In(type).OfType<TuplePositionType>();
    }

    private static IMistType TypeOf(IMistType type, Func<TuplePositionType, IMistType> read, BuilderContext context)
    {
        var positions = Positions(type).ToList();
        return TypeSubstitution.ForParameters(positions, positions.ConvertAll(position => read(position))).Apply(type, context.ProgramModel.TypeInterner);
    }

    private static IEnumerable<LambdaExpressionNode> Lambdas(Expression argument)
    {
        return argument switch
        {
            UnboundLambdaExpression lambda => [lambda.Lambda],
            TupleLiteralExpression tuple => tuple.Elements.SelectMany(Lambdas),
            _ => [],
        };
    }
}