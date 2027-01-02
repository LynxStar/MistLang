using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class ClosedOperatorBindingTests
{
    private const string MoneyDeclaration = """
        public struct Money
        {
            public int Cents = 0;
            public static Money operator +(Money left, Money right) { return new Money(); }
            public static bool operator ==(Money left, Money right) { return left.Cents == right.Cents; }
            public static bool operator !=(Money left, Money right) { return left.Cents != right.Cents; }
            public static bool operator !(Money money) { return money.Cents == 0; }
        }
        """;

    private readonly BindingFragments f = new();

    private ClassType Integer => f.Built.Type("Int32");

    [Fact]
    public void AGenericOwnersOperator_BindsItsDeclarationOverClosedOperandsAndResult()
    {
        var (tag, held, plus, _) = Tag();
        var closed = Of(tag, Integer);
        _ = f.Local("t", closed);

        var bound = Assert.IsType<BinaryExpression>(Bind(ParsedSyntax.Expression("t + t")));

        Assert.Same(plus, bound.Operator);
        Assert.Same(Integer, bound.Type);
        Assert.Equal(new IMistType[] { closed, closed }, bound.ParameterTypes);
        Assert.Same(Integer, bound.OperatorClosing.Apply(held, f.Built.Interner));
        Assert.Empty(bound.AmbiguousOperators);
        _ = Assert.IsType<LocalReferenceExpression>(bound.Left);
        _ = Assert.IsType<LocalReferenceExpression>(bound.Right);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void AGenericOwnersUnaryOperator_BindsItsClosedReturn()
    {
        var (tag, held, _, negate) = Tag();
        var closed = Of(tag, Integer);
        _ = f.Local("t", closed);

        var bound = Assert.IsType<UnaryExpression>(Bind(ParsedSyntax.Expression("-t")));

        Assert.Same(negate, bound.Operator);
        Assert.Same(closed, bound.Type);
        Assert.Same(Integer, bound.OperatorClosing.Apply(held, f.Built.Interner));
    }

    [Fact]
    public void AUserLogicalNotBindsTheSelectedOperatorAndItsReturnType()
    {
        var money = f.BuildStruct("Money", MoneyDeclaration);
        var boolean = f.Built.Type("Boolean");
        var logicalNot = Assert.Single(money.OperatorsList, op => op.Kind == OperatorKind.Exclamation);
        BodyBinder.BindDelegate(logicalNot, f.Builder);

        var local = Assert.IsType<LocalDeclarationStatement>(StatementBinder.BindStatement(
            ParsedSyntax.Statement("var empty = !new Money();"), f.Binding, f.Builder));
        var bound = Assert.IsType<UnaryExpression>(local.Initializer);

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        Assert.Equal(UnaryOperatorKind.LogicalNot, bound.OperatorKind);
        Assert.Same(logicalNot, bound.Operator);
        Assert.Same(boolean, bound.Type);
        Assert.Same(boolean, local.Local.Type);
        Assert.Same(money, Assert.Single(bound.ParameterTypes!));
        Assert.True(logicalNot.Modifiers.IsStatic);
        var parameter = Assert.Single(logicalNot.ParametersList);
        Assert.Same(money, parameter.Type);
        var body = Assert.IsType<ReturnStatement>(Assert.Single(logicalNot.Body!.Statements));
        var equality = Assert.IsType<BinaryExpression>(body.Value);
        Assert.Equal(BinaryOperatorKind.Equal, equality.OperatorKind);
        var cents = Assert.IsType<MemberAccessExpression>(equality.Left);
        Assert.Same(Assert.Single(money.FieldsList), Assert.IsType<FieldResult>(cents.Member).Field);
        Assert.Same(parameter, Assert.IsType<LocalReferenceExpression>(cents.Receiver).Local.Parameter);
        var zero = Assert.IsType<LiteralExpression>(equality.Right);
        Assert.Same(Integer, zero.Type);
        Assert.Equal(0, Assert.IsType<int>(zero.Value));
        var operand = Assert.IsType<NewExpression>(bound.Operand);
        Assert.Same(money, operand.Type);
        Assert.Null(operand.Constructor);
        Assert.Empty(operand.Arguments);
    }

    [Theory]
    [InlineData("a < b", "LessThan", "Int32", "Int64", "Boolean")]
    [InlineData("a == d", "Equal", "Int32", "Double", "Boolean")]
    [InlineData("s == \"b\"", "Equal", "String", "String", "Boolean")]
    [InlineData("p && false", "LogicalAnd", "Boolean", "Boolean", "Boolean")]
    [InlineData("color == Color.Red", "Equal", "Color", "Color", "Boolean")]
    [InlineData("color < Color.Green", "LessThan", "Color", "Color", "Boolean")]
    [InlineData("money == money", "Equal", "Money", "Money", "Boolean")]
    [InlineData("money + money", "Add", "Money", "Money", "Money")]
    [InlineData("box == box2", "Equal", "Box", "Box", "Boolean")]
    [InlineData("adult + 5", "Add", "AdultAge", "Int32", "Int32")]
    [InlineData("s + 1", "Add", "String", "Int32", "String")]
    [InlineData("1 + s", "Add", "Int32", "String", "String")]
    [InlineData("a * b", "Multiply", "Int32", "Int64", "Int64")]
    [InlineData("a / d", "Divide", "Int32", "Double", "Double")]
    [InlineData("s < 1", "LessThan", "String", "Int32", "Error")]
    public void AWrittenBinaryOperatorPreservesItsOperandOrderAndSelection(
        string text, string kind, string left, string right, string result)
    {
        var boolean = f.Built.Type("Boolean");
        var money = f.BuildStruct("Money", MoneyDeclaration);
        var plus = Assert.Single(money.OperatorsList, op => op.Kind == OperatorKind.Plus);
        var equal = Assert.Single(money.OperatorsList, op => op.Kind == OperatorKind.EqualEqual);
        var underlying = f.Built.Type("Byte");
        var color = f.BuildEnum("Color", "public enum Color : byte { Red, Green }");
        var red = Assert.Single(color.MembersList, member => member.Name == "Red");
        var green = Assert.Single(color.MembersList, member => member.Name == "Green");
        Assert.Same(underlying, color.UnderlyingType);
        var alias = f.BuildAlias("AdultAge", "type AdultAge = int >= 18;");
        var adult = Assert.IsType<RefinedType>(alias.AliasedType);
        var predicate = Assert.IsType<ComparisonPattern>(PatternBinder.BindRefinement(adult, f.Binding, f.Builder));
        Assert.Same(Integer, adult.BaseType);
        Assert.Equal(ComparisonKind.GreaterThanOrEqual, predicate.Kind);
        var minimum = Assert.IsType<LiteralExpression>(predicate.Bound);
        Assert.Same(Integer, minimum.Type);
        Assert.Equal(18, Assert.IsType<int>(minimum.Value));

        foreach(var statement in new[]
        {
            "int a = 1;", "long b = 2;", "double d = 1.5;", """string s = "a";""", "bool p = true;",
            "Color color = Color.Red;", "Money money = new Money();", "AdultAge adult = (AdultAge)20;",
            "var box = new { X = 1 };", "var box2 = new { X = 2 };",
        })
        {
            _ = Assert.IsType<LocalDeclarationStatement>(StatementBinder.BindStatement(
                ParsedSyntax.Statement(statement), f.Binding, f.Builder));
        }

        var box = Assert.IsType<AnonymousType>(f.Scope.Locals["box"].Type);
        Assert.Same(Integer, Assert.Single(box.Fields).Type);
        Assert.True(ConversionRelation.IsIdentity(box, f.Scope.Locals["box2"].Type));

        var keyword = result switch
        {
            "Boolean" or "Error" => "bool",
            "Int32" => "int",
            "Int64" => "long",
            "Double" => "double",
            "String" => "string",
            _ => result,
        };
        var local = Assert.IsType<LocalDeclarationStatement>(StatementBinder.BindStatement(
            ParsedSyntax.Statement($"{keyword} r = {text};"), f.Binding, f.Builder));
        var bound = Assert.IsType<BinaryExpression>(local.Initializer);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
        Assert.Equal(Enum.Parse<BinaryOperatorKind>(kind), bound.OperatorKind);
        Assert.Same(resolveType(left), bound.Left.Type);
        Assert.True(ConversionRelation.IsIdentity(resolveType(right), bound.Right.Type));
        Assert.Same(resolveType(result), bound.Type);
        Assert.Same(result == "Error" ? boolean : resolveType(result), local.Local.Type);
        Assert.Same(left == "Money" ? kind == "Add" ? plus : equal : null, bound.Operator);
        var tokens = text.Split(' ');
        assertOperand(bound.Left, tokens[0]);
        assertOperand(bound.Right, tokens[2]);
        if(right == "Color")
        {
            var member = Assert.IsType<EnumMemberResult>(Assert.IsType<MemberAccessExpression>(bound.Right).Member);
            Assert.Same(kind == "Equal" ? red : green, member.Member);
        }

        void assertOperand(Expression operand, string token)
        {
            switch(token)
            {
                case "1" or "5":
                    Assert.Equal(token == "1" ? 1 : 5, Assert.IsType<int>(Assert.IsType<LiteralExpression>(operand).Value));
                    break;
                case "false":
                    Assert.False(Assert.IsType<bool>(Assert.IsType<LiteralExpression>(operand).Value));
                    break;
                case "\"b\"":
                    Assert.Equal("b", Assert.IsType<LiteralExpression>(operand).Value);
                    break;
                case "Color.Red" or "Color.Green":
                    break;
                default:
                    Assert.Same(f.Scope.Locals[token], Assert.IsType<LocalReferenceExpression>(operand).Local);
                    break;
            }
        }

        IMistType resolveType(string name)
        {
            return name switch
            {
                "Color" => color,
                "Money" => money,
                "Box" => box,
                "AdultAge" => adult,
                "Error" => ErrorType.Instance,
                _ => f.Built.Type(name),
            };
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheBetterOverload_TypesAnInferredLocal(bool exactFirst)
    {
        var money = HandBuiltModel.Struct("Money");
        var text = f.Built.Type("String");
        Operator exact;
        if(exactFirst)
        {
            exact = Declare(money, OperatorKind.Plus, Integer, money, Integer);
            _ = Declare(money, OperatorKind.Plus, text, money, f.Built.Type("Int64"));
        }
        else
        {
            _ = Declare(money, OperatorKind.Plus, text, money, f.Built.Type("Int64"));
            exact = Declare(money, OperatorKind.Plus, Integer, money, Integer);
        }

        _ = f.Local("m", money);
        var statement = Assert.IsType<LocalDeclarationStatement>(StatementBinder.BindStatement(
            ParsedSyntax.Statement("var result = m + 1;"), f.Binding, f.Builder));

        Assert.Same(exact, Assert.IsType<BinaryExpression>(statement.Initializer).Operator);
        Assert.Same(Integer, statement.Local.Type);
    }

    [Fact]
    public void ADeclaredConversion_ConvertsTheOperandToTheClosedParameter()
    {
        var (tag, _, plus, _) = Tag();
        var closed = Of(tag, Integer);
        var meters = HandBuiltModel.Class("Meters");
        var toTag = HandBuiltModel.Conversion(meters, meters, closed);
        _ = f.Local("t", closed);
        _ = f.Local("m", meters);

        var bound = Assert.IsType<BinaryExpression>(Bind(ParsedSyntax.Expression("t + m")));

        Assert.Same(plus, bound.Operator);
        _ = Assert.IsType<LocalReferenceExpression>(bound.Left);
        var converted = Assert.IsType<ImplicitConversionExpression>(bound.Right);
        Assert.Same(toTag, converted.Operator);
        Assert.Same(closed, converted.Type);
    }

    [Fact]
    public void EquallyApplicableOperators_LeaveTheirTieToAnalysis()
    {
        var left = HandBuiltModel.Class("Left");
        var right = HandBuiltModel.Class("Right");
        var text = f.Built.Type("String");
        var fromLeft = Declare(left, OperatorKind.Plus, text, left, right);
        var fromRight = Declare(right, OperatorKind.Plus, text, left, right);
        _ = f.Local("l", left);
        _ = f.Local("r", right);

        var bound = Assert.IsType<BinaryExpression>(Bind(ParsedSyntax.Expression("l + r")));

        _ = Assert.IsType<ErrorType>(bound.Type);
        Assert.Null(bound.Operator);
        Assert.Equal(new[] { fromLeft, fromRight }, bound.AmbiguousOperators.Select(candidate => candidate.Declaration));
        Assert.True(FailureDependency.NeedsAnalysis(bound));
        Assert.False(PriorFailure.Of(bound));
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void OppositeOperandPreferencesLeaveOnlyTheUnbeatenOperatorsInDiscoveryOrder()
    {
        var shape = HandBuiltModel.Class("Shape");
        var circle = HandBuiltModel.Class("Circle", shape);
        var exactRight = Declare(shape, OperatorKind.Plus, Integer, shape, circle);
        _ = Declare(shape, OperatorKind.Plus, Integer, shape, shape);
        var exactLeft = Declare(shape, OperatorKind.Plus, Integer, circle, shape);
        _ = f.Local("c", circle);

        var bound = Assert.IsType<BinaryExpression>(Bind(ParsedSyntax.Expression("c + c")));

        Assert.Null(bound.Operator);
        Assert.Equal(new[] { exactRight, exactLeft }, bound.AmbiguousOperators.Select(candidate => candidate.Declaration));
        Assert.All(bound.AmbiguousOperators, candidate => Assert.Same(shape, candidate.Owner));
    }

    [Fact]
    public void AFailedOperand_KeepsItsCauseAndSelectsNothing()
    {
        var (tag, _, _, _) = Tag();
        _ = f.Local("broken", ErrorType.Instance, failed: true);
        _ = f.Local("t", Of(tag, Integer));

        var bound = Assert.IsType<BinaryExpression>(Bind(ParsedSyntax.Expression("broken + t")));

        _ = Assert.IsType<ErrorType>(bound.Type);
        Assert.Null(bound.Operator);
        Assert.Empty(bound.AmbiguousOperators);
        Assert.True(PriorFailure.Of(bound));
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    private Expression Bind(ExpressionNode expression)
    {
        return ExpressionBinder.BindExpression(expression, f.Binding, f.Builder);
    }

    private ConstructedType Of(ClassType definition, params IMistType[] arguments)
    {
        return f.Built.Interner.GetOrCreateConstructedType(definition, arguments);
    }

    private (ClassType Tag, TypeParameter Held, Operator Plus, Operator Negate) Tag()
    {
        var tag = HandBuiltModel.Class("Tag");
        var held = new TypeParameter("T", 0, tag.Scope, tag);
        tag.TypeParametersList.Add(held);
        var open = Of(tag, held);

        return (tag, held, Declare(tag, OperatorKind.Plus, held, open, open), Declare(tag, OperatorKind.Minus, open, open));
    }

    private static Operator Declare(MemberType owner, OperatorKind kind, IMistType returns, params IMistType[] parameters)
    {
        var declared = new Operator(
            kind, returns, [.. parameters.Select((type, i) => new Parameter($"p{i}", type))], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = owner,
        };
        owner.OperatorsList.Add(declared);
        return declared;
    }
}