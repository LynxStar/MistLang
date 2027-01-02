using Mist.Common.Diagnostics;
using Mist.Common.Source;
using Mist.Generated;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

internal static class LiteralBinder
{
    internal static Expression BindIntegerLiteral(SyntaxNode node, string lexeme, BuilderContext context)
    {
        var (value, wellKnown) = IntegerValue(lexeme);
        return Numeric(node, lexeme, value, wellKnown, context);
    }

    internal static Expression BindFloatLiteral(SyntaxNode node, string lexeme, BuilderContext context)
    {
        var (value, wellKnown) = RealValue(lexeme);
        return Numeric(node, lexeme, value, wellKnown, context);
    }

    internal static (object? Value, WellKnownType Type) IntegerValue(string lexeme)
    {
        return IntegerLiterals.Read(lexeme) is (var value, var wellKnown) ? (value, wellKnown) : (null, WellKnownTypes.UInt64);
    }

    internal static (object? Value, WellKnownType Type) RealValue(string lexeme)
    {
        var read = RealLiteralValues.Read(lexeme);
        var type = read.Kind switch
        {
            RealLiteralKind.Decimal => WellKnownTypes.Decimal,
            RealLiteralKind.Single => WellKnownTypes.Single,
            _ => WellKnownTypes.Double,
        };
        return (read.Value, type);
    }

    private static Expression Numeric(SyntaxNode node, string lexeme, object? value, WellKnownType wellKnown, BuilderContext context)
    {
        return (Expression)NumericLiteralReading.Bind(node, lexeme, value, new NumericLiteralSite(context, wellKnown));
    }

    internal static Expression BindCharLiteral(SyntaxNode node, string lexeme, BuilderContext context)
    {
        var value = CharacterLiterals.Decode(lexeme);
        var type = context.Resolver.LookupWellKnown(WellKnownTypes.Char);
        return new LiteralExpression(node, value, type);
    }

    internal static Expression BindBoolLiteral(SyntaxNode node, bool value, BuilderContext context)
    {
        var type = context.Resolver.LookupWellKnown(WellKnownTypes.Boolean);
        return new LiteralExpression(node, value, type);
    }

    internal static Expression BindStringLiteral(
        SyntaxNode node, string lexeme, BuilderContext context, IMistType? targetType = null)
    {
        return (Expression)TextLiteralReading.BindString(node, lexeme, targetType, new TextLiteralSite(context));
    }

    internal static RegexLiteralExpression? AsRegexLiteral(Expression bound, IMistType target)
    {
        var value = bound is LiteralExpression literal ? literal.Value : null;
        return TextLiteralReading.RegexBody(value, target) is { } body
            ? new RegexLiteralExpression(bound.Node, body, target)
            : null;
    }

    internal static Expression BindRegexLiteral(
        RegexLiteralExpressionPrimaryNode node, BuilderContext context)
    {
        return (Expression)TextLiteralReading.BindRegex(node, node.RegexLiteral.Lexeme, new TextLiteralSite(context));
    }

    internal static string Quoted(string raw)
    {
        return TextLiteralReading.Quoted(raw);
    }

    /// <summary>
    /// Each element binds against the corresponding element of the target tuple, so an element flows
    /// into an <c>unknown</c> slot or widens numerically exactly as it would in an assignment. A target
    /// of another arity supplies no element target at all, since it says nothing about what any one
    /// element should be.
    /// </summary>
    internal static Expression BindTupleLiteral(
        TupleLiteralExpressionPrimaryNode node, BindingContext ctx, BuilderContext context,
        Func<ExpressionNode, Expression>? bindElement = null)
    {
        var interner = context.ProgramModel.TypeInterner;
        var elements = new List<Expression>();
        var elementNames = new List<string?>();
        var recoveredThrough = 0;

        var elementNodes = GrammarRepetition.TwoLeadsAndRepeated(
            node.First, node.Rest, node.TupleLiteralElements);

        var target = ctx.TargetType;
        var targets = target is null ? null : TupleLiteralConversion.Slots(elementNodes.Count, target, interner);
        var result = ResultTypes.Of(target);
        var settlesDeferredElements = bindElement is null && target is not null && targets is null
            && (TupleLiteralConversion.HasSlots(elementNodes.Count, target, interner)
                || (result is not null && (TupleLiteralConversion.HasSlots(elementNodes.Count, result.Success, interner)
                    || TupleLiteralConversion.HasSlots(elementNodes.Count, result.Error, interner)))
                || CastOperatorSelection.HasImplicitTupleParameter(target, elementNodes.Count, interner));
        if(settlesDeferredElements)
        {
            bindElement = element => ArgumentBinder.BindTupleElement(element, ctx, context, deferOtherContexts: false);
        }

        for(var i = 0; i < elementNodes.Count; i++)
        {
            var (value, name) = elementNodes[i] switch
            {
                NamedTupleLiteralElementTupleLiteralElementNode named => (named.Value, named.Name.Lexeme),
                UnnamedTupleLiteralElementTupleLiteralElementNode unnamed => (unnamed.Value, null),
                _ => (null, null),
            };

            elementNames.Add(name);

            if(value is null)
            {
                elements.Add(new UnresolvedExpression(elementNodes[i]));
                continue;
            }

            var slot = targets?[i];
            var slotFailed = targets is not null
                && (ctx.TupleTargetElements?[i].IsFailed ?? PriorFailure.InTypeSlot(slot, ctx.TargetTypeIsFailed));
            using(ctx.PushTargetType(slot, slotFailed))
            {
                var bound = BindLiteralElement(value, ctx, context, ref recoveredThrough, bindElement);
                elements.Add(TupleArgumentConversion.IsDeferred(bound)
                    ? bound
                    : ImplicitConversions.At(bound, slot, interner, (ctx.Scope, context)));
            }
        }

        var tuple = Tuple(node, elements, elementNames, targets is not null, ctx, context);
        return settlesDeferredElements && target is not null && TupleArgumentConversion.IsDeferred(tuple)
            ? SettleTupleValue(tuple, target, ctx, context)
            : TupleLiteralSlots.Entering(tuple, target, interner);
    }

    internal static Expression SettleTupleValue(
        TupleLiteralExpression tuple, IMistType target, BindingContext ctx, BuilderContext context, bool targetIsFailed = false)
    {
        var interner = context.ProgramModel.TypeInterner;
        var trials = ArgumentBinder.TupleTrials(ctx, context);
        var site = (ctx.Scope, context);
        if(ResultTypes.Of(target) is { } result && result.Select(tuple, interner, trials) is { } selected)
        {
            var payload = SettleTuple(tuple, result.PayloadType(selected), ctx, context, targetIsFailed: targetIsFailed);
            return result.Construct(payload, selected, interner, site);
        }

        var called = CastOperatorSelection.Implicit(tuple, target, interner, trials: trials);
        if(called.Count == 0)
        {
            return SettleTuple(tuple, target, ctx, context, targetIsFailed: targetIsFailed);
        }

        var parameter = called.Count == 1 ? called[0].Parameter : null;
        var operand = SettleTuple(tuple, parameter, ctx, context, losslessOnly: true);
        return ImplicitConversions.Apply(operand, target, interner, site, called);
    }

    internal static TupleLiteralExpression SettleTuple(
        TupleLiteralExpression tuple, IMistType? target, BindingContext ctx, BuilderContext context, bool losslessOnly = false, bool targetIsFailed = false)
    {
        var interner = context.ProgramModel.TypeInterner;
        IMistType? constituent = null;
        if(target is not null && ConversionClassifier.Normalized(target, interner) is UnionType
            && !ConversionClassifier.IsImplicit(tuple.Type, target, interner))
        {
            var trials = ArgumentBinder.TupleTrials(ctx, context);
            constituent = losslessOnly ? CastOperatorSelection.LosslessTupleTarget(tuple, target, interner, trials)
                : TupleArgumentConversion.Target(tuple, target, interner, trials);
        }

        var slots = (constituent ?? target) is { } slotType ? TupleLiteralConversion.Slots(tuple, slotType, interner) : null;
        var elements = tuple.Elements.Select((element, i) =>
        {
            var slot = slots?[i];
            var slotFailed = PriorFailure.InTypeSlot(slot, targetIsFailed);
            return element switch
            {
                UnboundLambdaExpression lambda => LambdaTrials.BindAgainst(
                    lambda, slotFailed || TupleArgumentConversion.NeedsLambdaTarget(lambda, slot, interner) ? slot : null, ctx, context, slotFailed),
                UnboundContextualExpression contextual => ContextualExpressionTrials.BindAgainst(contextual, slot, ctx, context, slotFailed),
                MethodGroupExpression group => MethodGroupConversion.SettleArgument(group, slot ?? ErrorType.Instance, context, ctx.Scope),
                TupleLiteralExpression nested when !losslessOnly && slot is not null && TupleArgumentConversion.IsDeferred(nested)
                    => SettleTupleValue(nested, slot, ctx, context, slotFailed),
                TupleLiteralExpression nested when TupleArgumentConversion.IsDeferred(nested) => SettleTuple(nested, slot, ctx, context, losslessOnly, slotFailed),
                _ => element,
            };
        }).ToArray();
        var settled = Tuple(tuple.Node, elements, tuple.ElementNames, isTargetTyped: false, ctx, context);

        return constituent is null ? settled
            : ImplicitConversions.AtTupleElements(settled, target!, interner, (ctx.Scope, context), constituent, losslessOnly);
    }

    internal static TupleLiteralExpression Tuple(
        SyntaxNode node, IReadOnlyList<Expression> elements, IReadOnlyList<string?> names, bool isTargetTyped,
        BindingContext ctx, BuilderContext context)
    {
        var tupleType = context.ProgramModel.TypeInterner.GetOrCreateTupleType([.. elements.Select(element => element.Type)]);
        if(!elements.Any(TupleArgumentConversion.IsDeferred))
        {
            context.ProgramModel.CompositeApplications.Record(CompositeKind.Tuple, tupleType.ElementTypes, node, ctx.Scope, fromLiteral: true);
        }

        return new TupleLiteralExpression(node, elements, names, tupleType) { IsTargetTyped = isTargetTyped };
    }

    internal static Expression BindArrayLiteral(
        ArrayLiteralExpressionPrimaryNode node, BindingContext ctx, BuilderContext context, bool mayLackType = false)
    {
        if(FlagsBinder.Expected(ctx, context) is { } flags)
        {
            return FlagsBinder.BindLiteral(node, flags, ctx, context);
        }

        var targetElementType = ArrayElementType(ctx.TargetType);
        var elements = new List<Expression>();
        var recoveredThrough = 0;

        // With no array target the push clears whatever outer target was in effect, so a nested literal
        // infers from its own elements instead of inheriting an unrelated one.
        if(node.Elements is { } list)
        {
            using(ctx.PushTargetType(targetElementType, PriorFailure.InTypeSlot(targetElementType, ctx.TargetTypeIsFailed)))
            {
                foreach(var expression in list.Expressions.Prepend(list.First))
                {
                    var bound = BindLiteralElement(expression, ctx, context, ref recoveredThrough,
                        element => (mayLackType && targetElementType is null ? ArrayArguments.Bind(element, ctx, context) : null)
                            ?? ExpressionBinder.BindExpression(element, ctx, context));
                    var target = targetElementType is null ? null : BorrowedElements.EntryTarget(targetElementType, bound);
                    elements.Add(ImplicitConversions.At(bound, target, context.ProgramModel.TypeInterner, (ctx.Scope, context)));
                }
            }
        }

        if(ctx.TargetTypeIsFailed)
        {
            return new ErrorExpression(node, elements);
        }

        var elementType = targetElementType;

        if(elementType is null && elements.Count > 0)
        {
            elementType = elements.Exists(element => element is ArrayLiteralExpression { HasNoCommonType: true })
                ? null
                : CommonTypeInference.Infer(elements, context.Resolver.LookupWellKnown, context.ProgramModel.TypeInterner);

            if(elementType is null && mayLackType && !elements.Exists(PriorFailure.Of))
            {
                return new ArrayLiteralExpression(node, ErrorType.Instance, elements, context.Resolver.ConstructArray(ErrorType.Instance, elements.Count))
                {
                    HasNoCommonType = true,
                };
            }

            if(elementType is null)
            {
                ReportNoCommonType(elements, node, context);
            }

            if(elementType is null || elements.All(PriorFailure.Of))
            {
                return new ErrorExpression(node, elements);
            }

            elements = elements.ConvertAll(element => ImplicitConversions.At(element, elementType, context.ProgramModel.TypeInterner, (ctx.Scope, context)));
        }

        if(elementType is null)
        {
            context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.EmptyArrayLiteralNeedsTargetType, node, null);
            return new ErrorExpression(node);
        }

        var arrayType = context.Resolver.ConstructArray(elementType, elements.Count);
        return new ArrayLiteralExpression(node, elementType, elements, arrayType) { IsTargetTyped = targetElementType is not null };
    }

    internal static Expression BindLiteralElement(ExpressionNode node, BindingContext ctx, BuilderContext context,
        ref int recoveredThrough, Func<ExpressionNode, Expression>? bindElement = null)
    {
        if(node.Span.Start < recoveredThrough)
        {
            return new ErrorExpression(node);
        }

        var bound = bindElement is null ? ExpressionBinder.BindExpression(node, ctx, context) : bindElement(node);
        if(bound is ErrorExpression { Node.Origin: ParsedOrigin { SplitTypeArgumentListEnd: int end } })
        {
            recoveredThrough = end;
        }

        return bound;
    }

    internal static IMistType? ArrayElementType(IMistType? type)
    {
        if(type is ConstructedType constructed
            && constructed.Definition.FullyQualifiedName == WellKnownTypes.Array.FullyQualifiedName
            && constructed.TypeArguments.Count > 0)
        {
            return constructed.TypeArguments[0];
        }

        return null;
    }

    internal static void ReportNoCommonType(IReadOnlyList<Expression> elements, SyntaxNode node, BuilderContext context)
    {
        var (first, other) = CommonTypeInference.Disagreement(elements);
        context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.ArrayLiteralNoCommonElementType, node, null, DiagnosticSnapshot.Type(first), DiagnosticSnapshot.Type(other));
    }
}