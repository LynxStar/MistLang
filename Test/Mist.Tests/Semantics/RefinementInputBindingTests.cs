using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class RefinementInputBindingTests
{
    [Theory]
    [InlineData("3", "Int32", 3)]
    [InlineData("3u", "UInt32", 3u)]
    [InlineData("3ul", "UInt64", 3ul)]
    [InlineData("4294967296u", "UInt64", 4294967296ul)]
    [InlineData("0u", "UInt32", 0u)]
    [InlineData("0.1", "Double", 0.1)]
    [InlineData("0.1f", "Single", 0.1f)]
    [InlineData("0.05f", "Single", 0.05f)]
    [InlineData("0.5m", "Decimal", 0.5)]
    [InlineData("1.5m", "Decimal", 1.5)]
    [InlineData(""" "a\n\"b\\c" """, "String", """a\n\"b\\c""")]
    [InlineData(""" "a\\n\"b\\c" """, "String", """a\\n\"b\\c""")]
    [InlineData(""" "abc\n" """, "String", @"abc\n")]
    [InlineData(""" "a\"b" """, "String", """a\"b""")]
    public void WrittenLiteralsCarryTheirRuntimeTypesAndUninterpretedStringBodies(string spelling, string type, object value)
    {
        var f = new BindingFragments();
        f.Register(f.Built.Type("UInt64"));
        f.Register(f.Built.Type("Single"));
        f.Register(f.Built.Type("Decimal"));
        var bound = Assert.IsType<LiteralExpression>(ExpressionBinder.BindExpression(ParsedSyntax.Expression(spelling), f.Binding, f.Builder));

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        Assert.Same(f.Built.Type(type), bound.Type);
        Assert.Equal(type == "Decimal" ? Convert.ToDecimal(value, System.Globalization.CultureInfo.InvariantCulture) : value, bound.Value);
    }

    [Theory]
    [InlineData("-2.5", "Double", 2.5)]
    [InlineData("-0.0", "Double", 0.0)]
    [InlineData("-0.5f", "Single", 0.5f)]
    [InlineData("-value", "Double", null)]
    public void ARealNegationRetainsItsOperandAndOperator(string spelling, string type, object? literalValue)
    {
        var f = new BindingFragments();
        f.Register(f.Built.Type("Single"));
        var operandType = f.Built.Type(type);
        var local = Assert.IsType<LocalReferenceExpression>(f.Local("value", operandType));
        var negated = Assert.IsType<UnaryExpression>(ExpressionBinder.BindExpression(ParsedSyntax.Expression(spelling), f.Binding, f.Builder));

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        Assert.Equal(UnaryOperatorKind.Negate, negated.OperatorKind);
        Assert.Same(operandType, negated.Type);
        if(literalValue is null)
        {
            Assert.Same(local.Local, Assert.IsType<LocalReferenceExpression>(negated.Operand).Local);
        }
        else
        {
            AssertLiteral(negated.Operand, operandType, literalValue);
        }
    }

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

    [Fact]
    public void AnIntegralParameterWherePredicateRetainsItsOrderedInclusiveBounds()
    {
        var f = new BindingFragments();
        var type = f.Built.Type("Int32");
        var parameter = BindWhereParameter(f, "int", ">= -1 and <= 1");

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
        var syntax = ParsedSyntax.Parse(declaration, MistParser.WithPositions.ParseTypeAliasDeclaration);
        var name = syntax.Name.Lexeme;
        var refined = new RefinedType(baseType, Assert.IsAssignableFrom<RefinementPredicateNode>(syntax.Type.First.Refinement), name);
        f.Register(new TypeAlias(name, "Probe", f.Types, null, syntax) { AliasedType = refined });

        PredicateBinder.BindAll(f.Built.Model, f.Builder);

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        return refined.Predicate;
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
    [InlineData("xs.Length != 0", false, false, false)]
    [InlineData("0 != xs.Length", true, false, false)]
    [InlineData("!(xs.Length == 0)", false, true, true)]
    [InlineData("!(0 == xs.Length)", true, true, true)]
    [InlineData("!(xs.Length != 0)", false, false, true)]
    [InlineData("!(0 != xs.Length)", true, false, true)]
    [InlineData("xs.Length == 0", false, true, false)]
    public void SequenceLengthComparisonsRetainTheirOperandOrderAndNegation(string guard, bool reverse, bool equal, bool negated)
    {
        var fixture = new IntrinsicIndexBindingTests.Fixture();
        var f = fixture.Fragments;
        var array = f.Built.Type("Array<,>");
        var arrayType = f.Built.Interner.GetOrCreateConstructedType(array, [fixture.Integer, f.Built.Interner.GetOrCreateUnknownValue(fixture.Integer)]);
        var local = Assert.IsType<LocalReferenceExpression>(f.Local("xs", arrayType));
        var comparison = BindEqualityGuard(f, guard, equal, negated);

        var length = Assert.IsType<MemberAccessExpression>(reverse ? comparison.Right : comparison.Left);
        Assert.Same(local.Local, Assert.IsType<LocalReferenceExpression>(length.Receiver).Local);
        Assert.Same(array.TypeParametersList[1], Assert.IsType<TypeResult>(length.Member).Type);
        AssertLiteral(reverse ? comparison.Left : comparison.Right, fixture.Integer, 0);
    }

    [Theory]
    [InlineData("x != 0", false, false, false)]
    [InlineData("0 != x", true, false, false)]
    [InlineData("!(x == 0)", false, true, true)]
    [InlineData("!(0 == x)", true, true, true)]
    [InlineData("!(x != 0)", false, false, true)]
    public void IntegralLocalComparisonsRetainTheirOperandOrderAndNegation(string guard, bool reverse, bool equal, bool negated)
    {
        var f = new BindingFragments();
        var integer = f.Built.Type("Int32");
        var local = Assert.IsType<LocalReferenceExpression>(f.Local("x", integer));
        var comparison = BindEqualityGuard(f, guard, equal, negated);

        Assert.Same(local.Local, Assert.IsType<LocalReferenceExpression>(reverse ? comparison.Right : comparison.Left).Local);
        AssertLiteral(reverse ? comparison.Left : comparison.Right, integer, 0);
    }

    [Fact]
    public void ARealLocalGuardRetainsItsInclusiveLowerBound()
    {
        var f = new BindingFragments();
        var type = f.Built.Type("Double");
        var input = Assert.IsType<LocalReferenceExpression>(f.Local("input", type));
        var body = Bind(f, "if(input >= 0.0) { return; }");
        var branch = Assert.IsType<IfStatement>(Assert.Single(body.Statements));
        var comparison = Assert.IsType<BinaryExpression>(branch.Condition);

        Assert.Equal(BinaryOperatorKind.GreaterThanOrEqual, comparison.OperatorKind);
        Assert.Same(input.Local, Assert.IsType<LocalReferenceExpression>(comparison.Left).Local);
        AssertLiteral(comparison.Right, type, 0.0);
    }

    private static BinaryExpression BindEqualityGuard(BindingFragments f, string guard, bool equal, bool negated)
    {
        var branch = Assert.Single(Bind(f, $"if({guard}) {{ return; }}").Statements.OfType<IfStatement>());
        var condition = branch.Condition;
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
    [InlineData("i != -1 && xs.Length >= 2", false, false, false)]
    [InlineData("-1 != i && xs.Length >= 2", true, false, false)]
    [InlineData("!(i == -1) && xs.Length >= 2", false, true, false)]
    [InlineData("!(i != -1)", false, true, true)]
    public void BoundedIndexGuardsRetainTheNegativeConstantAndLengthComparison(string guard, bool reversed, bool negated, bool separate)
    {
        var fixture = new IntrinsicIndexBindingTests.Fixture();
        var f = fixture.Fragments;
        var array = f.Built.Type("Array<,>");
        var arrayType = f.Built.Interner.GetOrCreateConstructedType(array, [fixture.Integer, f.Built.Interner.GetOrCreateUnknownValue(fixture.Integer)]);
        var local = Assert.IsType<LocalReferenceExpression>(f.Local("xs", arrayType));
        var index = Assert.IsType<LocalReferenceExpression>(f.Local("i", fixture.Integer));
        var text = separate ? $"if({guard}) {{ return; }} if(xs.Length >= 2) {{ return; }}" : $"if({guard}) {{ return; }}";
        var branches = Bind(f, text).Statements.OfType<IfStatement>().ToList();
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
        Assert.Same(index.Local, Assert.IsType<LocalReferenceExpression>(reversed ? comparison.Right : comparison.Left).Local);
        var negative = Assert.IsType<UnaryExpression>(reversed ? comparison.Left : comparison.Right);
        Assert.Equal(UnaryOperatorKind.Negate, negative.OperatorKind);
        Assert.Same(fixture.Integer, negative.Type);
        AssertLiteral(negative.Operand, fixture.Integer, 1);
        Assert.Equal(BinaryOperatorKind.GreaterThanOrEqual, length.OperatorKind);
        var lengthAccess = Assert.IsType<MemberAccessExpression>(length.Left);
        Assert.Same(local.Local, Assert.IsType<LocalReferenceExpression>(lengthAccess.Receiver).Local);
        Assert.Same(array.TypeParametersList[1], Assert.IsType<TypeResult>(lengthAccess.Member).Type);
        AssertLiteral(length.Right, fixture.Integer, 2);
    }

    [Theory]
    [InlineData("float input = 0.1f; double copy = input;", "copy")]
    [InlineData("double input = 0.5; if(flag) { input = -0.75; } var copy = input;", "join")]
    [InlineData("double input = 2.5; input = -1.0; var copy = input;", "write")]
    [InlineData("double input = 2.5; var write = () => { input = -1.0; }; write(); var copy = input;", "captured write")]
    [InlineData("double Read() { return input; }", "return")]
    [InlineData("double Take(double p) where p > 0.0 { return p; } var copy = Take(-2.5);", "argument")]
    [InlineData("""string Take(string p) where p `[a-z]+` { return p; } var copy = Take("abc");""", "argument")]
    public void TheBinderRecordsTheStorageAndDestinationUsedForProof(string spelling, string form)
    {
        var f = new BindingFragments();
        f.Register(f.Built.Type("Single"));
        _ = f.Local("flag", f.Built.Type("Boolean"));
        if(form == "return")
        {
            _ = f.Local("input", f.Built.Type("Double"));
        }

        var body = Bind(f, spelling);
        var nodes = BodyWalker.DescendantsAndSelf(body).ToList();
        switch(form)
        {
            case "return":
                Assert.Same(f.Built.Type("Double"), Assert.Single(nodes.OfType<ReturnStatement>()).TargetType);
                break;
            case "argument":
                var function = Assert.Single(nodes.OfType<LocalFunctionStatement>());
                var call = Assert.Single(nodes.OfType<InvocationExpression>());
                Assert.Same(Assert.Single(function.Function.ParametersList).Type, Assert.Single(call.ParameterTypes!));
                break;
            default:
                var local = body.Statements.OfType<LocalDeclarationStatement>().Single(statement => statement.Local.Name == "input");
                var copy = body.Statements.OfType<LocalDeclarationStatement>().Single(statement => statement.Local.Name == "copy");
                Assert.Same(local.Local, Assert.IsType<LocalReferenceExpression>(copy.Initializer).Local);
                if(form == "copy")
                {
                    Assert.Same(f.Built.Type("Single"), local.Local.Type);
                    Assert.Same(f.Built.Type("Double"), copy.Local.Type);
                }
                else
                {
                    var target = Assert.IsType<LocalReferenceExpression>(Assert.Single(nodes.OfType<AssignmentExpression>()).Target);
                    Assert.Same(local.Local, target.Local);
                }

                break;
        }
    }

    [Fact]
    public void AStringJoinRetainsBothWrittenApostropheBodies()
    {
        var f = new BindingFragments();
        var text = f.Built.Type("String");
        var refined = RegisterRefinement(f, "Apostrophe", "String");
        var flag = Assert.IsType<LocalReferenceExpression>(f.Local("flag", f.Built.Type("Boolean")));
        var body = Bind(f, """string stored = "a\'"; if(flag) { stored = "a'"; } Apostrophe value = stored;""");
        var stored = Assert.IsType<LocalDeclarationStatement>(body.Statements[0]);
        var branch = Assert.IsType<IfStatement>(body.Statements[1]);
        var write = Assert.IsType<ExpressionStatement>(Assert.Single(branch.ThenBranch.Statements));
        var assignment = Assert.IsType<AssignmentExpression>(write.Expression);
        var value = Assert.IsType<LocalDeclarationStatement>(body.Statements[2]);

        AssertLiteral(stored.Initializer, text, @"a\'");
        AssertLiteral(assignment.Value, text, "a'");
        Assert.Same(flag.Local, Assert.IsType<LocalReferenceExpression>(branch.Condition).Local);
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
    [InlineData("Positive", "Double", "-2.5")]
    [InlineData("Unit", "Double", "0.5")]
    [InlineData("Outside", "Double", "-2.5")]
    [InlineData("NotZero", "Double", "-0.0")]
    [InlineData("FloatUnit", "Single", "0.5f")]
    [InlineData("Tenth", "Double", "0.1f")]
    [InlineData("FloatTenth", "Single", "0.05f")]
    [InlineData("DecimalUnit", "Decimal", "0.5m")]
    [InlineData("Named", "String", """ "x" """)]
    [InlineData("Other", "String", """ "y" """)]
    [InlineData("Escaped", "String", """ "a\n\"b\\c" """)]
    [InlineData("Letters", "String", """ "abc" """)]
    [InlineData("Either", "String", """ "a" """)]
    [InlineData("Digits", "String", """ "12" """)]
    [InlineData("Quoted", "String", """ "a\"b" """)]
    [InlineData("Apostrophe", "String", """ "a'" """)]
    [InlineData("NotLetters", "String", """ "123" """)]
    [InlineData("LetterOrDigit", "String", """ "abc" """)]
    [InlineData("IgnoreCase", "String", """ "I" """)]
    [InlineData("GlobalIgnoreCase", "String", """ "I" """)]
    [InlineData("Slow", "String", """ "aaa" """)]
    public void ExplicitlyTypedLocalsRetainTheirRegisteredRefinement(string name, string baseType, string initializer)
    {
        var f = new BindingFragments();
        f.Register(f.Built.Type("Single"));
        f.Register(f.Built.Type("Decimal"));
        var refined = RegisterRefinement(f, name, baseType);
        var body = Bind(f, $"{name} first = {initializer}; {name} value = first;");
        var first = Assert.IsType<LocalDeclarationStatement>(body.Statements[0]);
        var copy = Assert.IsType<LocalDeclarationStatement>(body.Statements[1]);

        Assert.Same(refined, first.Local.Type);
        Assert.Same(refined, copy.Local.Type);
        Assert.Same(first.Local, Assert.IsType<LocalReferenceExpression>(copy.Initializer).Local);
    }

    [Theory]
    [InlineData("Positive", "Double", "double Take(Positive p) { return p; } var value = Take(2.5);")]
    [InlineData("Positive", "Double", "double Take(Positive p) { return p; } var value = Take(-2.5);")]
    [InlineData("Letters", "String", """string Take(Letters p) { return p; } var value = Take("abc");""")]
    [InlineData("LetterOrDigit", "String", """string Take(LetterOrDigit p) { return p; } var value = Take("abc");""")]
    [InlineData("LetterOrDigit", "String", """string Take(LetterOrDigit p) { return p; } var value = Take("abc1");""")]
    [InlineData("FloatTenth", "Single", "float Take(FloatTenth p) { return p; } var value = Take(0.05f);")]
    [InlineData("FloatTenth", "Single", "float Take(FloatTenth p) { return p; } var value = Take(0.1f);")]
    public void ACallRetainsItsNamedRefinementInTheParameterSlot(string name, string baseType, string statements)
    {
        var f = new BindingFragments();
        f.Register(f.Built.Type("Single"));
        var refined = RegisterRefinement(f, name, baseType);
        var body = Bind(f, statements);
        var function = Assert.Single(body.Statements.OfType<LocalFunctionStatement>());
        var value = Assert.Single(body.Statements.OfType<LocalDeclarationStatement>());
        var call = Assert.IsType<InvocationExpression>(value.Initializer);

        Assert.Same(function.Function, call.Method);
        Assert.Same(refined, Assert.Single(function.Function.ParametersList).Type);
        Assert.NotNull(call.ParameterTypes);
        Assert.Same(refined, Assert.Single(call.ParameterTypes));
    }

    [Theory]
    [InlineData("Positive", "Double", "Positive Make() { return 2.5; } Positive value = Make();")]
    [InlineData("NotLetters", "String", """NotLetters Make() { return "123"; } NotLetters value = Make();""")]
    public void ACallRetainsItsNamedRefinementInTheResult(string name, string baseType, string statements)
    {
        var f = new BindingFragments();
        var refined = RegisterRefinement(f, name, baseType);
        var body = Bind(f, statements);
        var function = Assert.Single(body.Statements.OfType<LocalFunctionStatement>());
        var value = Assert.Single(body.Statements.OfType<LocalDeclarationStatement>());
        var call = Assert.IsType<InvocationExpression>(value.Initializer);

        Assert.Same(function.Function, call.Method);
        Assert.Same(refined, function.Function.ReturnType);
        Assert.Same(refined, call.Type);
        Assert.Same(refined, value.Local.Type);
    }

    [Theory]
    [InlineData("Positive", "Double", "Positive Make() { return -2.5; }")]
    [InlineData("NotLetters", "String", """NotLetters Make() { return "abc"; }""")]
    public void ALocalFunctionReturnRetainsItsDeclaredRefinedTarget(string name, string baseType, string declaration)
    {
        var f = new BindingFragments();
        var refined = RegisterRefinement(f, name, baseType);
        var body = Bind(f, declaration);
        var function = Assert.IsType<LocalFunctionStatement>(Assert.Single(body.Statements));
        var returned = Assert.IsType<ReturnStatement>(Assert.Single(function.Body.Statements));

        Assert.Same(refined, function.Function.ReturnType);
        Assert.Same(refined, returned.TargetType);
    }

    private static RefinedType RegisterRefinement(BindingFragments f, string name, string baseType)
    {
        var refined = HandBuiltModel.Refined(f.Built.Type(baseType), name);
        f.Register(refined);
        return refined;
    }

    private static Block Bind(BindingFragments f, string statements)
    {
        var syntax = ParsedSyntax.Block("{ " + statements + " }");
        var block = BodyBinder.BindStatementList(syntax, syntax.Statements, f.Scope, f.Binding, f.Builder);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
        return block;
    }
}