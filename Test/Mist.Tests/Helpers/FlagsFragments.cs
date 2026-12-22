using Mist.Generated;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Generators;
using static Mist.Tests.Helpers.BindingFragments;

namespace Mist.Tests.Helpers;

internal sealed class FlagsFragments
{
    public BindingFragments Fragments { get; } = new();

    public HandBuiltModel Built => Fragments.Built;

    public EnumType Access { get; }

    public EnumType Share { get; }

    public IMistType Integer => Built.Type("Int32");

    public IMistType Text => Built.Type("String");

    public FlagsFragments()
    {
        Fragments.Register(Built.Type("Array<,>"));
        Access = Flags("Access");
        Share = Flags("Share");
        _ = Fragments.Local("read", Access);
        _ = Fragments.Local("write", Access);
        _ = Fragments.Local("shared", Share);
        _ = Fragments.Local("number", Integer);
        _ = Fragments.Local("maybe", Optional(Access));
    }

    public IReadOnlyList<string> Errors => [.. Fragments.Diagnostics.ToImmutableArray().Select(diagnostic => diagnostic.Number.Value)];

    public IMistType Array(IMistType element)
    {
        return Fragments.Builder.Resolver.ConstructArray(element, null);
    }

    public IMistType Optional(IMistType type)
    {
        return Union(type, Built.Type("Void"));
    }

    public IMistType Union(params IMistType[] members)
    {
        return Built.Interner.GetOrCreateUnionType(members);
    }

    public Expression Bind(ExpressionNode expression, IMistType? target = null)
    {
        using(Fragments.Binding.PushTargetType(target))
        {
            return ExpressionBinder.BindExpression(expression, Fragments.Binding, Fragments.Builder);
        }
    }

    public static ExpressionNode Local(string name, params PostfixSuffixNode[] suffixes)
    {
        return Expression(Identifier(name), suffixes);
    }

    public static ExpressionNode Literal(params ExpressionNode[] elements)
    {
        return Expression(LiteralPrimary(elements));
    }

    public static ArrayLiteralExpressionPrimaryNode LiteralPrimary(params ExpressionNode[] elements)
    {
        var literal = At<ArrayLiteralExpressionPrimaryNode>();
        literal.Elements = elements.Length == 0 ? null : new ArrayElementListNode { First = elements[0], Expressions = [.. elements.Skip(1)] };
        return literal;
    }

    public static ExpressionNode Parenthesized(ExpressionNode inner)
    {
        var parenthesized = At<ParenthesizedExpressionPrimaryNode>();
        parenthesized.Inner = inner;
        return Expression(parenthesized);
    }

    public static ExpressionNode Equality(ExpressionNode left, ExpressionNode right, string written = "==")
    {
        var expression = Expression(MistAstGenerator.ExtractUnary(left));
        expression.AsAssignmentOrNull()!.Target.Left.Left.Left.Group0 = [new EqualityNodeGroup0 { Operator = Token(written), Right = Comparison(right).Left }];
        return expression;
    }

    public static ExpressionNode Coalesce(ExpressionNode left, params ExpressionNode[] fallbacks)
    {
        var expression = Expression(MistAstGenerator.ExtractUnary(left));
        expression.AsAssignmentOrNull()!.Target.LogicalOrs = [.. fallbacks.Select(fallback => fallback.AsAssignmentOrNull()!.Target.Left)];
        return expression;
    }

    public static ExpressionNode Cast(string type, ExpressionNode operand)
    {
        var cast = At<CastExpressionUnaryNode>();
        cast.TargetType = TypeName(type);
        cast.Operand = MistAstGenerator.ExtractUnary(operand);
        return Expression(cast);
    }

    public static ExpressionNode Assign(ExpressionNode target, string written, ExpressionNode value)
    {
        target.AsAssignmentOrNull()!.Group0 = new() { Operator = Token(written), Value = value };
        return target;
    }

    public static IndexSuffixPostfixSuffixNode Index(ExpressionNode index)
    {
        var suffix = At<IndexSuffixPostfixSuffixNode>();
        suffix.Index = index;
        return suffix;
    }

    public static MethodCallSuffixPostfixSuffixNode Call(string name, params ExpressionNode[] arguments)
    {
        var call = At<MethodCallSuffixPostfixSuffixNode>(50);
        call.Name = Token(name);
        call.Arguments = Arguments(arguments);
        return call;
    }

    public static ExpressionNode Selection(params ExpressionNode[] results)
    {
        var arms = results.Select(result => new SwitchArmNode { Pattern = Pattern(At<DiscardPatternPrimaryPatternNode>()), Result = result }).ToList();
        var selection = At<SwitchExpressionSuffixPostfixSuffixNode>();
        selection.Arms = new SwitchArmListNode { SwitchArm = arms[0], SwitchArms = [.. arms.Skip(1)] };
        return Local("number", selection);
    }

    public static PatternNode Pattern(PrimaryPatternNode primary)
    {
        return new()
        {
            OrPattern = new OrPatternNode { Left = new AndPatternNode { Left = new DirectPatternUnaryPatternNode { Primary = primary } } },
        };
    }

    private static EqualityNode Comparison(ExpressionNode expression)
    {
        return expression.AsAssignmentOrNull()!.Target.Left.Left.Left;
    }

    private EnumType Flags(string name)
    {
        var flags = HandBuiltModel.Enum(name, Integer);
        flags.IsFlags = true;
        Fragments.Register(flags);
        return flags;
    }
}