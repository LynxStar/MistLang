using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

internal static partial class PatternBinder
{
    private static Pattern? BindConstant(
        ConstantPatternPrimaryPatternNode node, IMistType scrutineeType, BuilderContext context)
    {
        // Not a comparison like every other constant: a regex says how a value must LOOK, and
        // nothing it could be compared against exists.
        if(node.Literal is RegexConstantConstantLiteralNode regex)
        {
            var lexeme = regex.Value.Lexeme;
            var raw = lexeme.Length >= 2 ? lexeme[1..^1] : lexeme;
            return new RegexPattern(node, scrutineeType, LiteralBinder.Quoted(raw));
        }

        var bound = node.Literal switch
        {
            IntegerConstantConstantLiteralNode integer =>
                LiteralBinder.BindIntegerLiteral(node, integer.Value.Lexeme, context),
            FloatConstantConstantLiteralNode floatConstant =>
                LiteralBinder.BindFloatLiteral(node, floatConstant.Value.Lexeme, context),
            StringConstantConstantLiteralNode stringConstant =>
                LiteralBinder.BindStringLiteral(node, stringConstant.Value.Lexeme, context),
            CharConstantConstantLiteralNode charConstant =>
                LiteralBinder.BindCharLiteral(node, charConstant.Value.Lexeme, context),
            TrueConstantConstantLiteralNode => LiteralBinder.BindBoolLiteral(node, true, context),
            FalseConstantConstantLiteralNode => LiteralBinder.BindBoolLiteral(node, false, context),
            _ => null,
        };

        return bound is null
            ? null
            : new ComparisonPattern(node, scrutineeType, ComparisonKind.Equal, bound)
            ;
    }

    private static Pattern BindComparison(
        SyntaxNode node,
        BitwiseXorNode constant,
        ComparisonKind kind,
        IMistType scrutineeType,
        BindingContext ctx,
        BuilderContext context)
    {
        Expression bound;
        using(ctx.PushTargetType(scrutineeType))
        using(ctx.PushOperand(true))
        {
            bound = OperatorBinder.BindBitwiseXor(constant, ctx, context);
        }

        return kind == ComparisonKind.Equal && bound is RegexLiteralExpression regex
            ? new RegexPattern(node, scrutineeType, regex.Pattern)
            : new ComparisonPattern(node, scrutineeType, kind, bound) { IsExactEquality = node is EqualRelationalPatternPrimaryPatternNode };
    }

}