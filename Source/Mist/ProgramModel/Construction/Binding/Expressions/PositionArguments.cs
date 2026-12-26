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

    public static (Expression Left, Expression Right) BinaryOperands(
        Expression left, BinaryOperatorKind op, Expression right, BindingContext ctx, BuilderContext context)
    {
        if(left.Type is TuplePositionType || right.Type is TuplePositionType)
        {
            var text = context.Resolver.LookupWellKnown(WellKnownTypes.String);
            var joins = op == BinaryOperatorKind.Add && (TypeIdentity.Same(left.Type, text) || TypeIdentity.Same(right.Type, text));
            var operands = Choose([left, right], [false, false], ctx, context, select, binary: true);
            return (operands[0], operands[1]);

            object? select(IReadOnlyList<Expression> pair)
            {
                // A union cannot participate in operator lookup, but the open parameter can already have a valid operator.
                var first = pair[0].Type is UnionType ? left : pair[0];
                var second = pair[1].Type is UnionType ? right : pair[1];
                var choice = OperatorAdmissibility.Binary(op, first.Type, second.Type, context.Resolver.LookupWellKnown,
                    OperatorAdmissibility.ConstantsOf(first, second), context.ProgramModel.TypeInterner);
                if(choice.Selected is { Declaration.Modifiers.IsIntrinsic: false } declared)
                {
                    return declared.Declaration;
                }

                return joins && choice.Type is not null ? text : null;
            }
        }

        return (typed(left), typed(right));

        Expression typed(Expression value)
        {
            return Mentions(value.Type) ? Typed(value, context.TupleReads.Read, ctx, context) : value;
        }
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
        Func<IReadOnlyList<Expression>, object?> select, bool binary = false, IReadOnlyList<Method>? candidates = null)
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
            return binary ? [.. arguments.Select(argument => argument.Type is TuplePositionType
                ? Operand(argument, context) : Typed(argument, reads.Read, ctx, context))] : arguments;
        }

        var triedPlainClass = false;
        var projected = open is Method { Modifiers.IsClrProjected: true } && candidates is not null
            && lambdas.Count == 0 && OnlyBuiltInTargets(arguments, candidates);
        if(CanKeepOpen(open) && reads.CanShare(agrees))
        {
            _ = given(null);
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

        if(binary && open is not Method { TypeParametersList.Count: > 0 })
        {
            return arguments;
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

        bool agrees(Func<TuplePositionType, IMistType> read)
        {
            if(open is not Method { Modifiers: { IsIntrinsic: true } or { IsClrProjected: true } })
            {
                return ReferenceEquals(open, answer(read));
            }

            if(projected && arguments.All(argument => argument.Type is not TuplePositionType position
                || read(position) is ClassType { DeclarationNode: not null, IsIntrinsic: false, BaseType: null, CastOperatorsList.Count: 0 }))
            {
                if(triedPlainClass)
                {
                    return true;
                }

                triedPlainClass = true;
                return ReferenceEquals(open, answer(read));
            }

            // The CLR can expose overloads absent from the Mist declaration, such as Console.WriteLine(char[]).
            var needsType = false;
            var choice = answer(position =>
            {
                var type = read(position);
                needsType |= Indexability.ArrayElement(type)?.FullyQualifiedName == WellKnownTypes.Char.FullyQualifiedName
                    || ConversionRelation.DeclaredOn(type).Any(conversion => conversion.Operator.IsImplicit);
                return type;
            });
            return !needsType && ReferenceEquals(open, choice);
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

    private static bool CanKeepOpen(object open)
    {
        return open is Method { TypeParametersList.Count: 0 } or Indexer or IMistType
            || (open is Method { TypeParametersList: [var parameter], ParametersList: [var argument] }
                && ReferenceEquals(argument.Type, parameter) && !parameter.IsPack);
    }

    private static bool OnlyBuiltInTargets(IReadOnlyList<Expression> arguments, IReadOnlyList<Method> candidates)
    {
        if(arguments.Any(argument => argument.Type is not TuplePositionType && Mentions(argument.Type)))
        {
            return false;
        }

        return candidates.All(method => method.Modifiers.IsClrProjected && method.TypeParametersList.Count == 0
            && method.ParametersList.All(parameter => EmittedType.IsRoot(parameter.Type) || EmittedType.IsPrimitive(parameter.Type)
                || (parameter.Type is ConstructedType constructed && WellKnownTypes.HasErasedLength(constructed.Definition))));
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