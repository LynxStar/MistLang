using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed partial class RefinementInputBindingTests
{
    [Theory]
    [InlineData("double", ">= 0.0 and <= 1.0", "and")]
    [InlineData("double", "(< 0.0 or > 1.0)", "or")]
    [InlineData("double", "not 0.0", "not value")]
    [InlineData("float", ">= 0.0f and <= 1.0f", "and")]
    [InlineData("double", "<= 0.1", "comparison")]
    [InlineData("float", "<= 0.1", "mixed precision")]
    [InlineData("decimal", ">= 0.0m and <= 1.0m", "and")]
    [InlineData("string", """ "x" """, "comparison")]
    [InlineData("string", """ not "x" """, "not value")]
    [InlineData("string", """ "a\n\"b\\c" """, "comparison")]
    [InlineData("string", """ "a'" """, "comparison")]
    [InlineData("string", "`[a-z]+`", "regex", "[a-z]+")]
    [InlineData("string", "`a|b`", "regex", "a|b")]
    [InlineData("string", @"`\d+`", "regex", @"\\d+")]
    [InlineData("string", """ `a"b` """, "regex", """a\"b""")]
    [InlineData("string", "not `[a-z]+`", "not regex", "[a-z]+")]
    [InlineData("string", @"(`[a-z]+` or `\d+`)", "or", "[a-z]+", @"\\d+")]
    [InlineData("string", "`(?i:i)`", "regex", "(?i:i)")]
    [InlineData("string", "`(?i)i`", "regex", "(?i)i")]
    [InlineData("int", "not 0", "not value")]
    [InlineData("int", "0", "comparison")]
    public void AWherePredicateRetainsItsOperatorsAndBounds(
        string type, string predicate, string shape, string? regex = null, string? alternative = null)
    {
        var f = new BindingFragments();
        f.Register(f.Built.Type("Single"));
        f.Register(f.Built.Type("Decimal"));
        var parameter = BindWhereParameter(f, type, predicate);
        switch(shape)
        {
            case "comparison": _ = Assert.IsType<ComparisonPattern>(parameter.Predicate); break;
            case "and": Assert.All(Assert.IsType<ConjunctionPattern>(parameter.Predicate).Operands, bound => Assert.IsType<ComparisonPattern>(bound)); break;
            case "or" when regex is null: Assert.Equal(2, Assert.IsType<DisjunctionPattern>(parameter.Predicate).Operands.Count); break;
            case "not value": _ = Assert.IsType<ComparisonPattern>(Assert.IsType<NegatedPattern>(parameter.Predicate).Operand); break;
            case "mixed precision":
                var bound = Assert.IsType<ComparisonPattern>(parameter.Predicate);
                Assert.Same(f.Built.Type("Single"), parameter.BaseType);
                Assert.Same(f.Built.Type("Double"), bound.Bound.Type);
                break;
            default:
                AssertRegexPredicate(parameter.Predicate, shape, Assert.IsType<string>(regex), alternative);
                break;
        }
    }

    [Fact]
    public void ARealParameterWherePredicateRetainsItsExclusiveLowerBound()
    {
        var f = new BindingFragments();
        var type = f.Built.Type("Double");
        var parameter = BindWhereParameter(f, "double", "> 0.0");

        Assert.Same(type, parameter.BaseType);
        AssertComparison(parameter.Predicate, ComparisonKind.GreaterThan, type, 0.0);
    }

    private static void AssertIntegralIndexBounds(RefinedType parameter, IMistType type)
    {
        Assert.Same(type, parameter.BaseType);
        var conjunction = Assert.IsType<ConjunctionPattern>(parameter.Predicate);
        Assert.Collection(conjunction.Operands,
            lower =>
            {
                var comparison = Assert.IsType<ComparisonPattern>(lower);
                Assert.Equal(ComparisonKind.GreaterThanOrEqual, comparison.Kind);
                var negated = Assert.IsType<UnaryExpression>(comparison.Bound);
                Assert.Equal(UnaryOperatorKind.Negate, negated.OperatorKind);
                Assert.Same(type, negated.Type);
                AssertLiteral(negated.Operand, type, 1);
            },
            upper => AssertComparison(upper, ComparisonKind.LessThanOrEqual, type, 1));
    }

    [Theory]
    [InlineData("type Positive = double > 0.0;", "Double", nameof(ComparisonKind.GreaterThan), "Double", 0.0)]
    [InlineData("type Tenth = double <= 0.1;", "Double", nameof(ComparisonKind.LessThanOrEqual), "Double", 0.1)]
    [InlineData("type FloatTenth = float <= 0.1;", "Single", nameof(ComparisonKind.LessThanOrEqual), "Double", 0.1)]
    [InlineData("""type Named = string "x";""", "String", nameof(ComparisonKind.Equal), "String", "x")]
    [InlineData("""type Escaped = string "a\n\"b\\c";""", "String", nameof(ComparisonKind.Equal), "String", """a\n\"b\\c""")]
    [InlineData("""type Apostrophe = string "a'";""", "String", nameof(ComparisonKind.Equal), "String", "a'")]
    [InlineData("type Zero = int 0;", "Int32", nameof(ComparisonKind.Equal), "Int32", 0)]
    [InlineData("type SmallAdult = byte >= 18;", "Byte", nameof(ComparisonKind.GreaterThanOrEqual), "Int32", 18)]
    public void ARefinedAliasRetainsItsComparison(string declaration, string baseType, string kind, string boundType, object value)
    {
        var f = new BindingFragments();
        f.Register(f.Built.Type("Single"));
        var predicate = BindAlias(f, declaration, f.Built.Type(baseType));

        AssertComparison(predicate, Enum.Parse<ComparisonKind>(kind), f.Built.Type(boundType), value);
    }

    public static TheoryData<string, string, object, object> InclusiveAliasBounds()
    {
        return new()
        {
            { "type Unit = double >= 0.0 and <= 1.0;", "Double", 0.0, 1.0 },
            { "type FloatUnit = float >= 0.0f and <= 1.0f;", "Single", 0.0f, 1.0f },
            { "type DecimalUnit = decimal >= 0.0m and <= 1.0m;", "Decimal", 0.0m, 1.0m },
        };
    }

    [Theory]
    [MemberData(nameof(InclusiveAliasBounds))]
    public void ARefinedAliasRetainsItsOrderedInclusiveBounds(string declaration, string type, object lower, object upper)
    {
        var f = new BindingFragments();
        f.Register(f.Built.Type("Single"));
        f.Register(f.Built.Type("Decimal"));
        var boundType = f.Built.Type(type);
        var predicate = Assert.IsType<ConjunctionPattern>(BindAlias(f, declaration, boundType));

        Assert.Collection(predicate.Operands,
            operand => AssertComparison(operand, ComparisonKind.GreaterThanOrEqual, boundType, lower),
            operand => AssertComparison(operand, ComparisonKind.LessThanOrEqual, boundType, upper));
    }

    [Fact]
    public void ARefinedAliasRetainsItsOrderedExclusiveAlternatives()
    {
        var f = new BindingFragments();
        var type = f.Built.Type("Double");
        var predicate = Assert.IsType<DisjunctionPattern>(BindAlias(f, "type Outside = double (< 0.0 or > 1.0);", type));

        Assert.Collection(predicate.Operands,
            operand => AssertComparison(operand, ComparisonKind.LessThan, type, 0.0),
            operand => AssertComparison(operand, ComparisonKind.GreaterThan, type, 1.0));
    }

    [Theory]
    [InlineData("type NotZero = double not 0.0;", "Double", 0.0)]
    [InlineData("""type Other = string not "x";""", "String", "x")]
    [InlineData("type NonZero = int not 0;", "Int32", 0)]
    public void ARefinedAliasRetainsItsNegatedEquality(string declaration, string type, object value)
    {
        var f = new BindingFragments();
        var boundType = f.Built.Type(type);
        var predicate = Assert.IsType<NegatedPattern>(BindAlias(f, declaration, boundType));

        AssertComparison(predicate.Operand, ComparisonKind.Equal, boundType, value);
    }

    [Theory]
    [InlineData("Letters", "`[a-z]+`", "regex", "[a-z]+")]
    [InlineData("Either", "`a|b`", "regex", "a|b")]
    [InlineData("Digits", @"`\d+`", "regex", @"\\d+")]
    [InlineData("Quoted", """ `a"b` """, "regex", """a\"b""")]
    [InlineData("NotLetters", "not `[a-z]+`", "not regex", "[a-z]+")]
    [InlineData("LetterOrDigit", @"(`[a-z]+` or `\d+`)", "or", "[a-z]+", @"\\d+")]
    [InlineData("IgnoreCase", "`(?i:i)`", "regex", "(?i:i)")]
    [InlineData("GlobalIgnoreCase", "`(?i)i`", "regex", "(?i)i")]
    [InlineData("Slow", "`(a+)+b`", "regex", "(a+)+b")]
    public void ARefinedAliasRetainsItsRegexPayloads(string name, string predicate, string shape, string regex, string? alternative = null)
    {
        var f = new BindingFragments();
        var bound = BindAlias(f, $"type {name} = string {predicate};", f.Built.Type("String"));

        AssertRegexPredicate(bound, shape, regex, alternative);
    }

    private static RefinedType BindWhereParameter(BindingFragments f, string type, string predicate)
    {
        var body = Bind(f, $"void Check({type} value) where value {predicate} {{ }}");
        var function = Assert.Single(body.Statements.OfType<LocalFunctionStatement>());
        var parameter = Assert.IsType<RefinedType>(Assert.Single(function.Function.ParametersList).Type);
        Assert.True(parameter.IsAnonymous);
        Assert.Same(parameter, Assert.Single(function.Parameters).Type);
        return parameter;
    }

    private static Pattern? BindAlias(BindingFragments f, string declaration, IMistType baseType)
    {
        return ResolveAlias(f, declaration, baseType).Predicate;
    }

    private static RefinedType ResolveAlias(BindingFragments f, string declaration, IMistType baseType)
    {
        var syntax = ParsedSyntax.Parse(declaration, MistParser.WithPositions.ParseTypeAliasDeclaration);
        var alias = new TypeAlias(syntax.Name.Lexeme, "Probe", f.Types, null, syntax);
        f.Register(alias);
        new TypeAliasBuilder(f.Builder, f.Builder.Resolver).Build(alias);
        var refined = Assert.IsType<RefinedType>(alias.AliasedType);

        PredicateBinder.BindAll(f.Built.Model, f.Builder);

        Assert.Same(baseType, refined.BaseType);
        Assert.Equal(alias.Name, refined.Name);
        Assert.NotNull(refined.Predicate);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
        return refined;
    }

    private static void AssertComparison(Pattern? pattern, ComparisonKind kind, IMistType type, object value)
    {
        var comparison = Assert.IsType<ComparisonPattern>(pattern);
        Assert.Equal(kind, comparison.Kind);
        AssertLiteral(comparison.Bound, type, value);
    }

    private static void AssertLiteral(Expression? expression, IMistType type, object value)
    {
        var literal = Assert.IsType<LiteralExpression>(expression);
        Assert.Same(type, literal.Type);
        Assert.Equal(value, literal.Value);
    }

    private static void AssertRegexPredicate(Pattern? predicate, string shape, string expected, string? alternative)
    {
        switch(shape)
        {
            case "or":
                var disjunction = Assert.IsType<DisjunctionPattern>(predicate);
                Assert.Collection(disjunction.Operands,
                    left => Assert.Equal(expected, Assert.IsType<RegexPattern>(left).Pattern),
                    right => Assert.Equal(alternative, Assert.IsType<RegexPattern>(right).Pattern));
                break;
            case "not regex":
                var negated = Assert.IsType<NegatedPattern>(predicate);
                Assert.Equal(expected, Assert.IsType<RegexPattern>(negated.Operand).Pattern);
                break;
            default:
                Assert.Equal(expected, Assert.IsType<RegexPattern>(predicate).Pattern);
                break;
        }
    }

    [Theory]
    [InlineData("if(xs.Length != 0) { return xs[0]; } return 0;", false, false, false)]
    [InlineData("if(0 != xs.Length) { return xs[0]; } return 0;", true, false, false)]
    [InlineData("if(!(xs.Length == 0)) { return xs[0]; } return 0;", false, true, true)]
    [InlineData("if(!(0 == xs.Length)) { return xs[0]; } return 0;", true, true, true)]
    [InlineData("if(!(xs.Length != 0)) { return 0; } return xs[0];", false, false, true, true)]
    [InlineData("if(!(0 != xs.Length)) { return 0; } return xs[0];", true, false, true, true)]
    [InlineData("if(xs.Length != 0) { return xs[0]; } else { return 0; }", false, false, false, false, true)]
    [InlineData("if(xs.Length != 0) { return xs[^1]; } return 0;", false, false, false, false, false, true)]
    [InlineData("if(0 != xs.Length) { xs[0] = 1; return xs[0]; } return 0;", true, false, false, false, false, false, true)]
    [InlineData("if(xs.Length == 0) { return 0; } return xs[0];", false, true, false, true)]
    public void SequenceLengthComparisonsGuardTheWrittenAccess(
        string statements, bool reversed, bool equal, bool negated, bool earlyReturn = false, bool hasElse = false,
        bool fromEnd = false, bool writes = false)
    {
        var fixture = new IntrinsicIndexBindingTests.Fixture(declaresArrayIndexer: false);
        var f = fixture.Fragments;
        var array = f.Built.Type("Array<,>");
        var sequence = f.Built.Interner.GetOrCreateConstructedType(array, [fixture.Integer, f.Built.Interner.GetOrCreateUnknownValue(fixture.Integer)]);
        var declaration = ParsedSyntax.Parse($"public static int At(int[] xs) {{ {statements} }}", MistParser.WithPositions.ParseMethodDeclaration);
        var (method, body) = BindGuard(f, declaration);
        var parameter = Assert.Single(method.ParametersList);
        var branch = Assert.IsType<IfStatement>(body.Statements[0]);
        var comparison = EqualityGuard(branch.Condition, equal, negated);
        var length = Assert.IsType<MemberAccessExpression>(reversed ? comparison.Right : comparison.Left);
        var local = Assert.IsType<LocalReferenceExpression>(length.Receiver).Local;
        Assert.Same(sequence, parameter.Type);
        Assert.Same(parameter, local.Parameter);
        Assert.Same(array.TypeParametersList[1], Assert.IsType<TypeResult>(length.Member).Type);
        AssertLiteral(reversed ? comparison.Left : comparison.Right, fixture.Integer, 0);

        var access = earlyReturn ? body.Statements[^1] : branch.ThenBranch.Statements[^1];
        var fallback = (earlyReturn, hasElse) switch
        {
            (true, _) => Assert.Single(branch.ThenBranch.Statements),
            (_, true) => Assert.Single(Assert.IsType<Block>(branch.ElseBranch).Statements),
            _ => body.Statements[^1],
        };
        var returned = Assert.IsType<ReturnStatement>(access);
        Assert.Same(fixture.Integer, returned.TargetType);
        AssertLiteral(Assert.IsType<ReturnStatement>(fallback).Value, fixture.Integer, 0);
        assertAccess(returned.Value);
        if(writes)
        {
            var write = Assert.IsType<ExpressionStatement>(branch.ThenBranch.Statements[0]);
            var assignment = Assert.IsType<AssignmentExpression>(write.Expression);
            assertAccess(assignment.Target);
            AssertLiteral(assignment.Value, fixture.Integer, 1);
        }

        void assertAccess(Expression? value)
        {
            var index = Assert.IsType<IndexExpression>(value);
            Assert.Same(local, Assert.IsType<LocalReferenceExpression>(index.Receiver).Local);
            Assert.Same(fixture.Integer, index.Type);
            Assert.Null(index.Indexer);
            Assert.Null(index.ParameterType);
            if(fromEnd)
            {
                var unary = Assert.IsType<UnaryExpression>(index.Index);
                Assert.Equal(UnaryOperatorKind.FromEnd, unary.OperatorKind);
                Assert.Same(f.Built.Type("Index"), unary.Type);
                AssertLiteral(unary.Operand, fixture.Integer, 1);
            }
            else
            {
                AssertLiteral(index.Index, fixture.Integer, 0);
            }
        }
    }

    [Theory]
    [InlineData("if(x != 0) { NonZero copy = x; return copy; } return 1;", false, false, false)]
    [InlineData("if(0 != x) { NonZero copy = x; return copy; } return 1;", true, false, false)]
    [InlineData("if(!(x == 0)) { NonZero copy = x; return copy; } return 1;", false, true, true)]
    [InlineData("if(!(0 == x)) { NonZero copy = x; return copy; } return 1;", true, true, true)]
    [InlineData("if(!(x != 0)) { return 1; } NonZero copy = x; return copy;", false, false, true, true)]
    [InlineData("if(x != 0) { return 1; } Zero copy = x; return copy;", false, false, false, true, true)]
    [InlineData("if(0 != x) { return 1; } Zero copy = x; return copy;", true, false, false, true, true)]
    public void IntegralLocalComparisonsGuardTheWrittenRefinement(
        string statements, bool reversed, bool equal, bool negated, bool earlyReturn = false, bool requiresZero = false)
    {
        var f = new BindingFragments();
        var integer = f.Built.Type("Int32");
        var target = RegisterRefinement(f, requiresZero ? "Zero" : "NonZero", "Int32");
        var declaration = ParsedSyntax.Parse($"public static int At(int x) {{ {statements} }}", MistParser.WithPositions.ParseMethodDeclaration);
        var (method, body) = BindGuard(f, declaration);
        var parameter = Assert.Single(method.ParametersList);
        var branch = Assert.IsType<IfStatement>(body.Statements[0]);
        var comparison = EqualityGuard(branch.Condition, equal, negated);
        var use = earlyReturn ? body.Statements : branch.ThenBranch.Statements;
        var copy = Assert.Single(use.OfType<LocalDeclarationStatement>());
        var returned = Assert.IsType<ReturnStatement>(use[^1]);
        var fallback = earlyReturn ? Assert.Single(branch.ThenBranch.Statements) : body.Statements[^1];

        var x = Assert.IsType<LocalReferenceExpression>(reversed ? comparison.Right : comparison.Left).Local;
        Assert.Same(integer, parameter.Type);
        Assert.Same(parameter, x.Parameter);
        AssertLiteral(reversed ? comparison.Left : comparison.Right, integer, 0);
        Assert.Same(target, copy.Local.Type);
        Assert.Same(x, Assert.IsType<LocalReferenceExpression>(copy.Initializer).Local);
        Assert.Same(integer, returned.TargetType);
        Assert.Same(copy.Local, Assert.IsType<LocalReferenceExpression>(returned.Value).Local);
        AssertLiteral(Assert.IsType<ReturnStatement>(fallback).Value, integer, 1);
    }

    [Fact]
    public void ARealLocalGuardRetainsItsInclusiveLowerBound()
    {
        var f = new BindingFragments();
        var type = f.Built.Type("Double");
        var refined = RegisterRefinement(f, "Positive", "Double");
        var (check, body) = BindCheck(f, "if(input >= 0.0) { Positive value = input; }");
        var input = check.ParametersList[0];
        var branch = Assert.IsType<IfStatement>(Assert.Single(body.Statements));
        var comparison = Assert.IsType<BinaryExpression>(branch.Condition);

        Assert.Equal(BinaryOperatorKind.GreaterThanOrEqual, comparison.OperatorKind);
        var tested = Assert.IsType<LocalReferenceExpression>(comparison.Left);
        Assert.Same(input, tested.Local.Parameter);
        AssertLiteral(comparison.Right, type, 0.0);
        var destination = Assert.IsType<LocalDeclarationStatement>(Assert.Single(branch.ThenBranch.Statements));
        Assert.Same(refined, destination.Local.Type);
        Assert.Same(tested.Local, Assert.IsType<LocalReferenceExpression>(destination.Initializer).Local);
    }

    private static BinaryExpression EqualityGuard(Expression condition, bool equal, bool negated)
    {
        if(negated)
        {
            var not = Assert.IsType<UnaryExpression>(condition);
            Assert.Equal(UnaryOperatorKind.LogicalNot, not.OperatorKind);
            condition = not.Operand;
        }

        var comparison = Assert.IsType<BinaryExpression>(condition);
        Assert.Equal(equal ? BinaryOperatorKind.Equal : BinaryOperatorKind.NotEqual, comparison.OperatorKind);
        return comparison;
    }

    [Theory]
    [InlineData("if(i != -1 && xs.Length >= 2) { return xs[i]; } return 0;", false, false, false)]
    [InlineData("if(-1 != i && xs.Length >= 2) { return xs[i]; } return 0;", true, false, false)]
    [InlineData("if(!(i == -1) && xs.Length >= 2) { return xs[i]; } return 0;", false, true, false)]
    [InlineData("if(!(i != -1)) { return 0; } if(xs.Length >= 2) { return xs[i]; } return 0;", false, true, true)]
    public void BoundedIndexGuardsRetainTheNegativeConstantAndLengthComparison(string statements, bool reversed, bool negated, bool separate)
    {
        var fixture = new IntrinsicIndexBindingTests.Fixture(declaresArrayIndexer: false);
        var f = fixture.Fragments;
        var array = f.Built.Type("Array<,>");
        var arrayType = f.Built.Interner.GetOrCreateConstructedType(array, [fixture.Integer, f.Built.Interner.GetOrCreateUnknownValue(fixture.Integer)]);
        var declaration = ParsedSyntax.Parse($"public static int At(int[] xs, int i) where i >= -1 and <= 1 {{ {statements} }}",
            MistParser.WithPositions.ParseMethodDeclaration);
        var (method, body) = BindGuard(f, declaration);
        Assert.Equal(2, method.ParametersList.Count);
        var arrayParameter = method.ParametersList[0];
        var indexParameter = method.ParametersList[1];
        Assert.Same(arrayType, arrayParameter.Type);
        var type = Assert.IsType<RefinedType>(indexParameter.Type);
        Assert.True(type.IsAnonymous);
        var branches = body.Statements.OfType<IfStatement>().ToList();
        AssertIntegralIndexBounds(type, fixture.Integer);
        Expression compared;
        BinaryExpression length;
        if(separate)
        {
            Assert.Equal(2, branches.Count);
            compared = branches[0].Condition;
            length = Assert.IsType<BinaryExpression>(branches[1].Condition);
        }
        else
        {
            var and = Assert.IsType<BinaryExpression>(Assert.Single(branches).Condition);
            Assert.Equal(BinaryOperatorKind.LogicalAnd, and.OperatorKind);
            compared = and.Left;
            length = Assert.IsType<BinaryExpression>(and.Right);
        }

        if(negated)
        {
            var not = Assert.IsType<UnaryExpression>(compared);
            Assert.Equal(UnaryOperatorKind.LogicalNot, not.OperatorKind);
            compared = not.Operand;
        }

        var comparison = Assert.IsType<BinaryExpression>(compared);
        Assert.Equal(negated && !separate ? BinaryOperatorKind.Equal : BinaryOperatorKind.NotEqual, comparison.OperatorKind);
        var index = Assert.IsType<LocalReferenceExpression>(reversed ? comparison.Right : comparison.Left).Local;
        Assert.Same(indexParameter, index.Parameter);
        var negative = Assert.IsType<UnaryExpression>(reversed ? comparison.Left : comparison.Right);
        Assert.Equal(UnaryOperatorKind.Negate, negative.OperatorKind);
        Assert.Same(fixture.Integer, negative.Type);
        AssertLiteral(negative.Operand, fixture.Integer, 1);
        Assert.Equal(BinaryOperatorKind.GreaterThanOrEqual, length.OperatorKind);
        var lengthAccess = Assert.IsType<MemberAccessExpression>(length.Left);
        var local = Assert.IsType<LocalReferenceExpression>(lengthAccess.Receiver).Local;
        Assert.Same(arrayParameter, local.Parameter);
        Assert.Same(array.TypeParametersList[1], Assert.IsType<TypeResult>(lengthAccess.Member).Type);
        AssertLiteral(length.Right, fixture.Integer, 2);
        var access = Assert.IsType<IndexExpression>(Assert.IsType<ReturnStatement>(Assert.Single(branches[^1].ThenBranch.Statements)).Value);
        Assert.Same(local, Assert.IsType<LocalReferenceExpression>(access.Receiver).Local);
        Assert.Same(index, Assert.IsType<LocalReferenceExpression>(access.Index).Local);
        Assert.Same(type, access.Index.Type);
        Assert.Null(access.Indexer);
        Assert.Null(access.ParameterType);
        Assert.Same(fixture.Integer, access.Type);
    }

    private static (Method Method, Block Body) BindCheck(BindingFragments f, string statements)
    {
        var syntax = ParsedSyntax.Parse($"public static void Check(double input, string inputText, bool flag) {{ {statements} }}",
            MistParser.WithPositions.ParseMethodDeclaration);
        var (method, body) = BindGuard(f, syntax);
        Assert.True(method.Modifiers.IsStatic);
        Assert.Equal(new[] { f.Built.Type("Double"), f.Built.Type("String"), f.Built.Type("Boolean") },
            method.ParametersList.Select(parameter => parameter.Type));
        return (method, body);
    }

    private static (Method Method, Block Body) BindGuard(BindingFragments f, MethodDeclarationNode declaration)
    {
        var owner = new ClassType("Guarded", "Probe", f.Types, null, null);
        f.Register(owner);
        var resolver = f.Builder.Resolver;
        var parameters = new ParameterBuilder(resolver, f.Builder.Attributes, f.Diagnostics);
        new MethodBuilder(f.Builder, resolver, new DelegateResolver(f.Builder, parameters, resolver), new ConstraintResolver(f.Builder, resolver))
            .Resolve(declaration, owner);
        var method = Assert.Single(owner.MethodsList);
        PredicateBinder.BindAll(f.Built.Model, f.Builder);
        var body = BodyBinder.BindDelegateBody(method, f.Builder).Body;
        Assert.Empty(f.Diagnostics.ToImmutableArray());
        return (method, body);
    }

    [Fact]
    public void AStringJoinRetainsBothWrittenApostropheBodies()
    {
        var f = new BindingFragments();
        var text = f.Built.Type("String");
        var refined = RegisterRefinement(f, "Apostrophe", "String");
        var (check, body) = BindCheck(f, """string stored = "a\'"; if(flag) { stored = "a'"; } Apostrophe value = stored;""");
        var stored = Assert.IsType<LocalDeclarationStatement>(body.Statements[0]);
        var branch = Assert.IsType<IfStatement>(body.Statements[1]);
        var write = Assert.IsType<ExpressionStatement>(Assert.Single(branch.ThenBranch.Statements));
        var assignment = Assert.IsType<AssignmentExpression>(write.Expression);
        var value = Assert.IsType<LocalDeclarationStatement>(body.Statements[2]);

        AssertLiteral(stored.Initializer, text, @"a\'");
        AssertLiteral(assignment.Value, text, "a'");
        Assert.Same(check.ParametersList[2], Assert.IsType<LocalReferenceExpression>(branch.Condition).Local.Parameter);
        Assert.Same(stored.Local, Assert.IsType<LocalReferenceExpression>(assignment.Target).Local);
        Assert.Same(stored.Local, Assert.IsType<LocalReferenceExpression>(value.Initializer).Local);
        Assert.Same(refined, value.Local.Type);
    }

    [Fact]
    public void NegationOfARefinedDoubleLocalBindsItsReferenceAndReturnsDouble()
    {
        var f = new BindingFragments();
        var refined = RegisterRefinement(f, "Positive", "Double");
        var body = Bind(f, "Positive first = 2.5; Positive value = -first;");
        var first = Assert.IsType<LocalDeclarationStatement>(body.Statements[0]);
        var value = Assert.IsType<LocalDeclarationStatement>(body.Statements[1]);
        var negated = Assert.IsType<UnaryExpression>(value.Initializer);
        var operand = Assert.IsType<LocalReferenceExpression>(negated.Operand);

        AssertLiteral(first.Initializer, f.Built.Type("Double"), 2.5);
        Assert.Same(refined, value.Local.Type);
        Assert.Same(first.Local, operand.Local);
        Assert.Same(refined, operand.Type);
        Assert.Equal(UnaryOperatorKind.Negate, negated.OperatorKind);
        Assert.Same(f.Built.Type("Double"), negated.Type);
    }

    [Fact]
    public void NegationOfARefinedDoubleParameterBindsItsReferenceAndReturnsDouble()
    {
        var f = new BindingFragments();
        var refined = RegisterRefinement(f, "Positive", "Double");
        var body = Bind(f, "void Forward(Positive first) { Positive value = -first; }");
        var function = Assert.IsType<LocalFunctionStatement>(Assert.Single(body.Statements));
        var value = Assert.IsType<LocalDeclarationStatement>(Assert.Single(function.Body.Statements));
        var negated = Assert.IsType<UnaryExpression>(value.Initializer);
        var operand = Assert.IsType<LocalReferenceExpression>(negated.Operand);

        Assert.Same(refined, value.Local.Type);
        Assert.Same(Assert.Single(function.Parameters), operand.Local);
        Assert.Same(refined, operand.Type);
        Assert.Equal(UnaryOperatorKind.Negate, negated.OperatorKind);
        Assert.Same(f.Built.Type("Double"), negated.Type);
    }

    [Theory]
    [InlineData("Positive", "Double", "double Take(Positive p) { return p; } var value = Take(2.5);", 2.5)]
    [InlineData("Positive", "Double", "double Take(Positive p) { return p; } var value = Take(-2.5);", 2.5, true)]
    [InlineData("Letters", "String", """string Take(Letters p) { return p; } var value = Take("abc");""", "abc")]
    [InlineData("LetterOrDigit", "String", """string Take(LetterOrDigit p) { return p; } var value = Take("abc");""", "abc")]
    [InlineData("LetterOrDigit", "String", """string Take(LetterOrDigit p) { return p; } var value = Take("abc1");""", "abc1")]
    [InlineData("FloatTenth", "Single", "float Take(FloatTenth p) { return p; } var value = Take(0.05f);", 0.05f)]
    [InlineData("FloatTenth", "Single", "float Take(FloatTenth p) { return p; } var value = Take(0.1f);", 0.1f)]
    [InlineData(null, "Double", "double Take(double p) where p > 0.0 { return p; } var value = Take(2.5);", 2.5)]
    [InlineData(null, "Double", "double Take(double p) where p > 0.0 { return p; } var value = Take(-2.5);", 2.5, true)]
    [InlineData(null, "String", """string Take(string p) where p `[a-z]+` { return p; } var value = Take("abc");""", "abc")]
    [InlineData(null, "String", """string Take(string p) where p `[a-z]+` { return p; } var value = Take("123");""", "123")]
    public void ACallRetainsItsRefinedParameterSlotAndWrittenArgument(
        string? name, string baseType, string statements, object argument, bool negated = false)
    {
        var f = ValueFixture();
        var type = f.Built.Type(baseType);
        var named = name is null ? null : RegisterRefinement(f, name, baseType);
        var body = Bind(f, statements);
        var function = Assert.Single(body.Statements.OfType<LocalFunctionStatement>());
        var value = Assert.Single(body.Statements.OfType<LocalDeclarationStatement>());
        var call = Assert.IsType<InvocationExpression>(value.Initializer);
        var refined = Assert.IsType<RefinedType>(Assert.Single(function.Function.ParametersList).Type);

        if(named is not null)
        {
            Assert.Same(named, refined);
        }
        else if(baseType == "Double")
        {
            AssertComparison(refined.Predicate, ComparisonKind.GreaterThan, type, 0.0);
        }
        else
        {
            Assert.Equal("[a-z]+", Assert.IsType<RegexPattern>(refined.Predicate).Pattern);
        }

        Assert.Same(type, refined.BaseType);
        Assert.Same(type, value.Local.Type);
        Assert.Same(type, call.Type);
        Assert.Same(function.Function, call.Method);
        Assert.Same(function.Function, Assert.IsType<MethodReferenceExpression>(call.Receiver).Method);
        Assert.Same(refined, Assert.Single(call.ParameterTypes!));
        var returned = Assert.IsType<ReturnStatement>(Assert.Single(function.Body.Statements));
        Assert.Same(type, returned.TargetType);
        Assert.Same(Assert.Single(function.Parameters), Assert.IsType<LocalReferenceExpression>(returned.Value).Local);
        AssertValue(Assert.Single(call.Arguments), type, argument, negated);
    }

    [Theory]
    [InlineData("Positive", "Double", "Positive Make() { return 2.5; } Positive value = Make();", 2.5)]
    [InlineData("NotLetters", "String", """NotLetters Make() { return "123"; } NotLetters value = Make();""", "123")]
    public void ACallRetainsItsNamedRefinementInTheResult(string name, string baseType, string statements, object literal)
    {
        var f = new BindingFragments();
        var refined = RegisterRefinement(f, name, baseType);
        var body = Bind(f, statements);
        var function = Assert.Single(body.Statements.OfType<LocalFunctionStatement>());
        var value = Assert.Single(body.Statements.OfType<LocalDeclarationStatement>());
        var call = Assert.IsType<InvocationExpression>(value.Initializer);
        var returned = Assert.IsType<ReturnStatement>(Assert.Single(function.Body.Statements));

        Assert.Same(function.Function, call.Method);
        Assert.Same(refined, function.Function.ReturnType);
        Assert.Same(refined, call.Type);
        Assert.Same(refined, value.Local.Type);
        Assert.Same(refined, returned.TargetType);
        AssertValue(returned.Value, refined.BaseType, literal);
    }

    [Theory]
    [InlineData("Positive", "Double", "Positive Make() { return -2.5; }", 2.5, true)]
    [InlineData("NotLetters", "String", """NotLetters Make() { return "abc"; }""", "abc", false)]
    public void ALocalFunctionReturnRetainsItsDeclaredRefinedTarget(
        string name, string baseType, string declaration, object literal, bool negated)
    {
        var f = new BindingFragments();
        var refined = RegisterRefinement(f, name, baseType);
        var body = Bind(f, declaration);
        var function = Assert.IsType<LocalFunctionStatement>(Assert.Single(body.Statements));
        var returned = Assert.IsType<ReturnStatement>(Assert.Single(function.Body.Statements));

        Assert.Same(refined, function.Function.ReturnType);
        Assert.Same(refined, returned.TargetType);
        AssertValue(returned.Value, refined.BaseType, literal, negated);
    }

    private static RefinedType RegisterRefinement(BindingFragments f, string name, string baseType)
    {
        var target = name switch
        {
            "Positive" => "double > 0.0",
            "Unit" => "double >= 0.0 and <= 1.0",
            "Outside" => "double (< 0.0 or > 1.0)",
            "NotZero" => "double not 0.0",
            "FloatUnit" => "float >= 0.0f and <= 1.0f",
            "Tenth" => "double <= 0.1",
            "FloatTenth" => "float <= 0.1",
            "DecimalUnit" => "decimal >= 0.0m and <= 1.0m",
            "Named" => """string "x" """,
            "Other" => """string not "x" """,
            "Escaped" => """string "a\n\"b\\c" """,
            "Letters" => "string `[a-z]+`",
            "Either" => "string `a|b`",
            "Digits" => @"string `\d+`",
            "Quoted" => """string `a"b`""",
            "Apostrophe" => """string "a'" """,
            "NotLetters" => "string not `[a-z]+`",
            "LetterOrDigit" => @"string (`[a-z]+` or `\d+`)",
            "IgnoreCase" => "string `(?i:i)`",
            "GlobalIgnoreCase" => "string `(?i)i`",
            "Slow" => "string `(a+)+b`",
            "Zero" => "int 0",
            "NonZero" => "int not 0",
            _ => throw new ArgumentOutOfRangeException(nameof(name)),
        };
        return ResolveAlias(f, $"type {name} = {target};", f.Built.Type(baseType));
    }

    private static Block Bind(BindingFragments f, string statements)
    {
        var syntax = ParsedSyntax.Block("{ " + statements + " }");
        var block = BodyBinder.BindStatementList(syntax, syntax.Statements, f.Scope, f.Binding, f.Builder);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
        return block;
    }
}