using System.Collections.Immutable;
using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

internal static partial class OperatorBinder
{
    private static Expression BindUnary(UnaryNode node, BindingContext ctx, BuilderContext context)
    {
        switch(node)
        {
            case PostfixExpressionUnaryNode postfixExpression:
                return PostfixBinder.BindPostfix(postfixExpression.Primary, ctx, context);

            case NegateUnaryNode negate:
                {
                    // A minus in front of an integer literal makes a negative number whose type C# decides:
                    // int.MinValue and long.MinValue have no literal of their own, and an unsuffixed literal
                    // too large for int negates to a long.
                    if(negate.Operand is PostfixExpressionUnaryNode { Primary: { Target: IntegerLiteralExpressionPrimaryNode literal, Suffix.IsEmpty: true } }
                        && IntegerLiterals.ReadNegated(literal.IntegerLiteral.Lexeme) is (var boundary, var wellKnown))
                    {
                        return new LiteralExpression(node, boundary, context.Resolver.LookupWellKnown(wellKnown));
                    }

                    var operand = BindUnary(negate.Operand, ctx, context);
                    var choice = OperatorAdmissibility.Unary(UnaryOperatorKind.Negate, operand.Type, context.ProgramModel.TypeInterner);
                    var negated = NegatedLiteralType(operand) is { } promoted
                        ? context.Resolver.LookupWellKnown(promoted)
                        : choice.Type;

                    return MakeUnary(node, UnaryOperatorKind.Negate, operand, negated, choice, ctx, context);
                }

            case PrefixIncrementUnaryNode prefix:
                {
                    Expression target;
                    using(ctx.PushWriteTarget(AssignmentTargets.AccessNodeOf(prefix.Operand), StorageAccess.ReadWrite))
                    using(ctx.PushTargetType(null))
                    {
                        target = BindUnary(prefix.Operand, ctx, context);
                    }

                    return CompoundAssignmentBinder.BindIncrement(node, target, prefix.Operator.Lexeme, IncrementForm.Prefix, ctx, context);
                }

            case BitwiseNotUnaryNode bitwiseNot:
                {
                    var operand = BitwiseOperands.ComplementOperand(FlagOperand(BindUnary(bitwiseNot.Operand, ctx, context), ctx, context), ctx.TargetType);
                    var choice = OperatorAdmissibility.Unary(UnaryOperatorKind.BitwiseNot, operand.Type);
                    return MakeUnary(node, UnaryOperatorKind.BitwiseNot, operand, choice.Type, choice, ctx, context);
                }

            case LogicalNotUnaryNode logicalNot:
                {
                    var operand = BindUnary(logicalNot.Operand, ctx, context);
                    var choice = OperatorAdmissibility.Unary(UnaryOperatorKind.LogicalNot, operand.Type, context.ProgramModel.TypeInterner);

                    return MakeUnary(node, UnaryOperatorKind.LogicalNot, operand, choice.Type, choice, ctx, context);
                }

            // `^1` is an OFFSET FROM THE END and not the integer 1. An element access tells the two
            // apart by type, so the offset has one of its own.
            case FromEndExpressionUnaryNode fromEnd:
                {
                    var operand = BindUnary(fromEnd.Operand, ctx, context);
                    return new UnaryExpression(
                        node,
                        UnaryOperatorKind.FromEnd,
                        operand,
                        context.Resolver.LookupWellKnown(WellKnownTypes.Index));
                }

            case AsyncBlockExpressionUnaryNode or AsyncHintBlockExpressionUnaryNode or AsyncExpressionUnaryNode or AwaitExpressionUnaryNode:
                return (Expression)AsyncOperandBinding.Bind(node, new AsyncSteps(ctx, context));

            case CastExpressionUnaryNode cast:
                return BindCast(cast, ctx, context);

            default:
                return new UnresolvedExpression(node);
        }
    }

    private static WellKnownType? NegatedLiteralType(Expression operand)
    {
        if(operand is not LiteralExpression)
        {
            return null;
        }

        var lexeme = operand.Node switch
        {
            IntegerLiteralExpressionPrimaryNode literal => literal.IntegerLiteral.Lexeme,
            HexLiteralExpressionPrimaryNode literal => literal.HexLiteral.Lexeme,
            BinaryLiteralExpressionPrimaryNode literal => literal.BinaryLiteral.Lexeme,
            _ => null,
        };

        return lexeme is null ? null : IntegerLiterals.NegatedType(lexeme);
    }

    /// <summary>
    /// Typed by what <see cref="OperatorAdmissibility"/> gives the operator over these operands, or the error
    /// type where no operator admits them: the operator rule reports that against the operands, and an
    /// error-typed result keeps everything downstream from complaining about it a second time.
    /// </summary>
    private static Expression MakeBinary(
        Storm.Runtime.SyntaxNode node, Expression left, BinaryOperatorKind op, Expression right, BindingContext ctx, BuilderContext context)
    {
        return MakeBinary(node, left, op, right, ctx, context, out _);
    }

    internal static Expression MakeBinary(
        Storm.Runtime.SyntaxNode node, Expression left, BinaryOperatorKind op, Expression right, BindingContext ctx, BuilderContext context,
        out ArithmeticProof.Verdict? verdict)
    {
        verdict = null;
        if(BitwiseOperators.IsBinary(op))
        {
            (left, right) = BitwiseOperands.Contextualize(op, FlagOperand(left, ctx, context), FlagOperand(right, ctx, context));
        }

        var interner = context.ProgramModel.TypeInterner;
        var choice = OperatorAdmissibility.Binary(
            op, left.Type, right.Type, context.Resolver.LookupWellKnown,
            OperatorAdmissibility.ConstantsOf(left, right), interner);
        var selected = choice.Selected;
        var numeric = ResultTypes.Of(choice.Type)?.Success ?? choice.Type;

        if(selected is null or { Declaration.Modifiers.IsIntrinsic: true } && numeric is not null
            && Judge(op, numeric, left, right, ctx) is { } judged)
        {
            verdict = judged;
            if(verdict == ArithmeticProof.Verdict.Invalid)
            {
                context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.InvalidArithmetic, node, null);
            }
            else if(verdict == ArithmeticProof.Verdict.Fallible
                && Fallible(node, numeric, left, op, right, ctx, context) is { } fallible)
            {
                return fallible;
            }
            else if(verdict == ArithmeticProof.Verdict.SafeGuardedRemainder
                && StandardCall(node, "ResultArithmetic", "Remainder" + HelperSuffix(numeric), [left, right], ctx, context) is { } guarded)
            {
                return guarded;
            }

            choice = choice with { Type = numeric };
        }

        if(selected is not null)
        {
            var arguments = selected.Declaration.TypeParametersList.Select(parameter => selected.Closing.Apply(parameter, interner)).ToArray();
            context.ProgramModel.GenericCalls.Record(selected.Declaration, arguments);
            context.ProgramModel.ConstructorConstraintClosures.RecordMethod(selected.Declaration, arguments, selected.Closing, node, ctx.Scope);
        }

        var operands = ImplicitConversions.AtParameters([left, right], selected?.Declaration, selected?.ParameterTypes, interner, (ctx.Scope, context));

        return new BinaryExpression(node, operands[0], op, operands[1], choice.Type ?? ErrorType.Instance)
        {
            Operator = selected?.Declaration,
            OperatorClosing = selected?.Closing ?? TypeSubstitution.Empty,
            ParameterTypes = selected?.ParameterTypes,
            AmbiguousOperators = choice.Tied,
        };
    }

    private static ArithmeticProof.Verdict? Judge(
        BinaryOperatorKind op, IMistType numeric, Expression left, Expression right, BindingContext ctx)
    {
        return RealRequirement.KindOf(numeric) == RealKind.Decimal
            && op is BinaryOperatorKind.Add or BinaryOperatorKind.Subtract or BinaryOperatorKind.Multiply or BinaryOperatorKind.Divide or BinaryOperatorKind.Modulo
            ? DecimalArithmeticProof.Judge(op, DecimalOperandFacts.For(ctx, ctx.Scope, left), DecimalOperandFacts.For(ctx, ctx.Scope, right))
            : ArithmeticProof.Judge(op, numeric, OperandFacts.For(ctx, ctx.Scope, left), OperandFacts.For(ctx, ctx.Scope, right),
                IntegerOperandValue.Exact(ctx, ctx.Scope, left), IntegerOperandValue.Exact(ctx, ctx.Scope, right));
    }

    private static Expression? Fallible(
        Storm.Runtime.SyntaxNode node, IMistType numeric, Expression left, BinaryOperatorKind op, Expression right,
        BindingContext ctx, BuilderContext context)
    {
        return StandardCall(node, "ResultArithmetic", CheckedName(op, numeric), [left, right], ctx, context);
    }

    internal static string CheckedName(BinaryOperatorKind op, IMistType numeric)
    {
        var verb = op switch
        {
            BinaryOperatorKind.Add => "AddChecked",
            BinaryOperatorKind.Subtract => "SubtractChecked",
            BinaryOperatorKind.Multiply => "MultiplyChecked",
            BinaryOperatorKind.Divide => "DivideChecked",
            _ => "RemainderChecked",
        };

        return verb + HelperSuffix(numeric);
    }

    private static string HelperSuffix(IMistType numeric)
    {
        if(numeric.FullyQualifiedName == WellKnownTypes.Int32.FullyQualifiedName)
        {
            return string.Empty;
        }

        var fqn = numeric.FullyQualifiedName;
        var dot = fqn.LastIndexOf('.');

        return dot < 0 ? fqn : fqn[(dot + 1)..];
    }

    private static Expression? StandardCall(
        Storm.Runtime.SyntaxNode node, string typeName, string methodName, IReadOnlyList<Expression> operands,
        BindingContext ctx, BuilderContext context)
    {
        if(context.ProgramModel.FindType("Standard", typeName) is not { } owner)
        {
            return null;
        }

        var (found, _, _) = MemberResolution.Resolve(
            owner, methodName, MemberVisibility.InstanceAndStatic, node, context, ctx.Scope, reportMissing: false);

        if(found is not MethodGroupResult { Methods: [var method, ..] } || method.ParametersList.Count != operands.Count)
        {
            return null;
        }

        var interner = context.ProgramModel.TypeInterner;
        var parameters = method.ParametersList.ConvertAll(parameter => parameter.Type);
        var arguments = operands.Select((operand, i) => ImplicitConversions.At(operand, parameters[i], interner, (ctx.Scope, context))).ToList();
        var callee = new MemberAccessExpression(
            node, new TypeReferenceExpression(node, owner), methodName, method.ReturnType, [], isConditional: false, new MethodGroupResult([method]));

        return new InvocationExpression(node, callee, arguments, method.ReturnType, method, parameters);
    }

    private static UnaryExpression MakeUnary(
        UnaryNode node, UnaryOperatorKind op, Expression operand, IMistType? type, OperatorChoice choice, BindingContext ctx, BuilderContext context)
    {
        var selected = choice.Selected;
        if(selected is not null)
        {
            var arguments = selected.Declaration.TypeParametersList.Select(parameter => selected.Closing.Apply(parameter, context.ProgramModel.TypeInterner)).ToArray();
            context.ProgramModel.GenericCalls.Record(selected.Declaration, arguments);
            context.ProgramModel.ConstructorConstraintClosures.RecordMethod(selected.Declaration, arguments, selected.Closing, node, ctx.Scope);
        }

        var converted = ImplicitConversions.AtParameters([operand], selected?.Declaration, selected?.ParameterTypes, context.ProgramModel.TypeInterner, (ctx.Scope, context));

        return new UnaryExpression(node, op, converted[0], type ?? ErrorType.Instance)
        {
            Operator = selected?.Declaration,
            OperatorClosing = selected?.Closing ?? TypeSubstitution.Empty,
            ParameterTypes = selected?.ParameterTypes,
            AmbiguousOperators = choice.Tied,
        };
    }

    internal static BinaryOperatorKind MapOperator(string? lexeme)
    {
        return lexeme switch
        {
            "&" => BinaryOperatorKind.BitwiseAnd,
            "|" => BinaryOperatorKind.BitwiseOr,
            "^" => BinaryOperatorKind.ExclusiveOr,
            "<<" => BinaryOperatorKind.LeftShift,
            ">>" => BinaryOperatorKind.RightShift,
            "+" => BinaryOperatorKind.Add,
            "-" => BinaryOperatorKind.Subtract,
            "*" => BinaryOperatorKind.Multiply,
            "/" => BinaryOperatorKind.Divide,
            "%" => BinaryOperatorKind.Modulo,
            "==" => BinaryOperatorKind.Equal,
            "!=" => BinaryOperatorKind.NotEqual,
            "<" => BinaryOperatorKind.LessThan,
            ">" => BinaryOperatorKind.GreaterThan,
            "<=" => BinaryOperatorKind.LessThanOrEqual,
            ">=" => BinaryOperatorKind.GreaterThanOrEqual,
            "&&" => BinaryOperatorKind.LogicalAnd,
            "||" => BinaryOperatorKind.LogicalOr,
            _ => BinaryOperatorKind.Add,
        };
    }

    internal static bool IsBare<T>(ImmutableArray<T> repeatedOperands)
    {
        return repeatedOperands.IsDefaultOrEmpty;
    }
}