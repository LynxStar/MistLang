using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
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

    public static Expression Operand(Expression value, BuilderContext context, bool writing = false)
    {
        if(value.Type is not TuplePositionType position)
        {
            return value;
        }

        var type = context.TupleReads.Read(position);
        if(type is TypeParameter)
        {
            Refuse(value, position, context);
            return value;
        }

        // A compound assignment needs the original place even when the closing changes its type.
        if(writing && value is LocalReferenceExpression local)
        {
            return new LocalReferenceExpression(local.Node!, local.Local, element: type);
        }

        return value is MemberAccessExpression access
            ? new MemberAccessExpression(access.Node!, access.Receiver, access.MemberName, type, access.TypeArguments, access.IsConditional, access.Member, access.IsFailed)
            {
                Captures = access.Captures,
                BoundReceiverType = access.BoundReceiverType,
                PresentType = access.PresentType,
                MovesReceiver = access.MovesReceiver,
            }
            : new ImplicitConversionExpression(value.Node, value, type, []);
    }

    public static Expression BinaryOperand(Expression value, BindingContext ctx, BuilderContext context)
    {
        if(context.TupleReads.Current is not { } reads || value.Type is TuplePositionType)
        {
            return Operand(value, context);
        }

        return Mentions(value.Type) ? Typed(value, reads.Read, ctx, context) : value;
    }

    public static Expression Condition(Expression value, Scope scope, BuilderContext context)
    {
        var boolean = context.Resolver.LookupWellKnown(WellKnownTypes.Boolean);
        var operand = Operand(value, context);
        var converted = ImplicitConversions.DeclaredAt(operand, boolean, context.ProgramModel.TypeInterner, (scope, context));
        if(context.TupleReads.Current is not null && operand.Type is not (TuplePositionType or ErrorType)
            && !TypeIdentity.Same(converted.Type, boolean)
            && ConditionPosition(value) is { } position)
        {
            Refuse(value, position, context);
        }

        return converted;
    }

    private static TuplePositionType? ConditionPosition(Expression value)
    {
        return value switch
        {
            { Type: TuplePositionType position } => position,
            BinaryExpression binary => ConditionPosition(binary.Left) ?? ConditionPosition(binary.Right),
            UnaryExpression unary => ConditionPosition(unary.Operand),
            ImplicitConversionExpression conversion => ConditionPosition(conversion.Operand),
            _ => TupleReadBinding.SourcePosition(value),
        };
    }

    private static void Refuse(Expression value, TuplePositionType position, BuilderContext context)
    {
        context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.PackElementOfUnknownType, value.Node, null, new NameValue(position.Name),
            new NameValue(position.Shape.ElementTypes.OfType<SpreadType>().First().Operand.Name));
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

        if(open is Method { TypeParametersList.Count: 0 } && arguments is [{ Type: TuplePositionType single }]
            && !writtenRef[0] && reads.CanShare(single, type =>
                type is ClassType { DeclarationNode: not null, IsIntrinsic: false, BaseType: null, CastOperatorsList.Count: 0 }
                && ReferenceEquals(open, answer(_ => type))))
        {
            return arguments;
        }

        var chosen = answer(reads.Read);
        if(chosen is not null && !readings.IsTrying && reads.IsPartial && reads.Judged.Any(disagrees))
        {
            var typed = given(reads.Read);
            var index = Math.Max(typed.FindIndex(argument => Mentions(argument.Type)), 0);
            var position = Positions(typed[index].Type).FirstOrDefault() ?? reads.Partial.First();
            Refuse(arguments[index], position, context);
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