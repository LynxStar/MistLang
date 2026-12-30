using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

public sealed partial class RefinementInputBindingTests
{
    [Theory]
    [InlineData("Positive value = 2.5;", "Positive", "Double", "Double", 2.5)]
    [InlineData("Positive value = 3;", "Positive", "Double", "Int32", 3)]
    [InlineData("Positive value = 3u;", "Positive", "Double", "UInt32", 3u)]
    [InlineData("Positive value = 3ul;", "Positive", "Double", "UInt64", 3ul)]
    [InlineData("Positive value = 4294967296u;", "Positive", "Double", "UInt64", 4294967296ul)]
    [InlineData("Unit value = 0.5;", "Unit", "Double", "Double", 0.5)]
    [InlineData("Unit value = 0.0;", "Unit", "Double", "Double", 0.0)]
    [InlineData("Unit value = 1.0;", "Unit", "Double", "Double", 1.0)]
    [InlineData("Outside value = -2.5;", "Outside", "Double", "Double", 2.5, true)]
    [InlineData("NotZero value = -2.5;", "NotZero", "Double", "Double", 2.5, true)]
    [InlineData("FloatUnit value = 0.5f;", "FloatUnit", "Single", "Single", 0.5f)]
    [InlineData("DecimalUnit value = 0.5m;", "DecimalUnit", "Decimal", "Decimal", 0.5)]
    [InlineData("Named value = \"x\";", "Named", "String", "String", "x")]
    [InlineData("Other value = \"y\";", "Other", "String", "String", "y")]
    [InlineData("Escaped value = \"a\\n\\\"b\\\\c\";", "Escaped", "String", "String", "a\\n\\\"b\\\\c")]
    [InlineData("Letters value = \"abc\";", "Letters", "String", "String", "abc")]
    [InlineData("Either value = \"a\";", "Either", "String", "String", "a")]
    [InlineData("Either value = \"b\";", "Either", "String", "String", "b")]
    [InlineData("Digits value = \"12\";", "Digits", "String", "String", "12")]
    [InlineData("Quoted value = \"a\\\"b\";", "Quoted", "String", "String", "a\\\"b")]
    [InlineData("FloatTenth value = 0.05f;", "FloatTenth", "Single", "Single", 0.05f)]
    [InlineData("NotLetters value = \"123\";", "NotLetters", "String", "String", "123")]
    [InlineData("LetterOrDigit value = \"abc\";", "LetterOrDigit", "String", "String", "abc")]
    [InlineData("LetterOrDigit value = \"123\";", "LetterOrDigit", "String", "String", "123")]
    [InlineData("Positive value = -2.5;", "Positive", "Double", "Double", 2.5, true)]
    [InlineData("Positive value = 0u;", "Positive", "Double", "UInt32", 0u)]
    [InlineData("Unit value = 1.5;", "Unit", "Double", "Double", 1.5)]
    [InlineData("NotZero value = -0.0;", "NotZero", "Double", "Double", 0.0, true)]
    [InlineData("FloatUnit value = -0.5f;", "FloatUnit", "Single", "Single", 0.5f, true)]
    [InlineData("DecimalUnit value = 1.5m;", "DecimalUnit", "Decimal", "Decimal", 1.5)]
    [InlineData("Tenth value = 0.1f;", "Tenth", "Double", "Single", 0.1f)]
    [InlineData("Named value = \"anything\";", "Named", "String", "String", "anything")]
    [InlineData("Other value = \"x\";", "Other", "String", "String", "x")]
    [InlineData("Escaped value = \"a\\\\n\\\"b\\\\c\";", "Escaped", "String", "String", "a\\\\n\\\"b\\\\c")]
    [InlineData("Letters value = \"abc1\";", "Letters", "String", "String", "abc1")]
    [InlineData("Letters value = \"abc\\n\";", "Letters", "String", "String", "abc\\n")]
    [InlineData("Either value = \"ab\";", "Either", "String", "String", "ab")]
    [InlineData("Digits value = \"x12\";", "Digits", "String", "String", "x12")]
    [InlineData("FloatTenth value = 0.1f;", "FloatTenth", "Single", "Single", 0.1f)]
    [InlineData("NotLetters value = \"abc\";", "NotLetters", "String", "String", "abc")]
    [InlineData("LetterOrDigit value = \"abc1\";", "LetterOrDigit", "String", "String", "abc1")]
    [InlineData("IgnoreCase value = \"I\";", "IgnoreCase", "String", "String", "I")]
    [InlineData("GlobalIgnoreCase value = \"I\";", "GlobalIgnoreCase", "String", "String", "I")]
    public void ARefinedLocalRetainsItsTypeAndWrittenLiteral(
        string statement, string name, string baseType, string literalType, object value, bool negated = false)
    {
        var f = ValueFixture();
        var refined = RegisterRefinement(f, name, baseType);
        var local = Assert.IsType<LocalDeclarationStatement>(Assert.Single(Bind(f, statement).Statements));

        Assert.Same(refined, local.Local.Type);
        AssertValue(local.Initializer, f.Built.Type(literalType), value, negated);
    }

    [Fact]
    public void ALongRegexSubjectRemainsTheCompleteWrittenLiteral()
    {
        var f = new BindingFragments();
        var subject = new string('a', 10000);
        var target = RegisterRefinement(f, "Slow", "String");
        var local = Assert.IsType<LocalDeclarationStatement>(Assert.Single(Bind(f, $"Slow value = \"{subject}\";").Statements));

        Assert.Same(target, local.Local.Type);
        AssertValue(local.Initializer, target.BaseType, subject);
    }

    [Theory]
    [InlineData("Positive value = input;", "Positive", "Double", "input")]
    [InlineData("Letters value = inputText;", "Letters", "String", "inputText")]
    [InlineData("NotLetters value = inputText;", "NotLetters", "String", "inputText")]
    [InlineData("LetterOrDigit value = inputText;", "LetterOrDigit", "String", "inputText")]
    public void AnUnknownSourceRemainsAReferenceAtTheRefinedDestination(string statement, string name, string baseType, string inputName)
    {
        var f = ValueFixture();
        var input = Assert.IsType<LocalReferenceExpression>(f.Local(inputName, f.Built.Type(baseType)));
        var refined = RegisterRefinement(f, name, baseType);
        var value = Assert.IsType<LocalDeclarationStatement>(Assert.Single(Bind(f, statement).Statements));

        Assert.Same(refined, value.Local.Type);
        Assert.Same(input.Local, Assert.IsType<LocalReferenceExpression>(value.Initializer).Local);
        Assert.Same(input.Type, value.Initializer!.Type);
    }

    [Theory]
    [InlineData("double number = 2.5; var copy = number; Positive value = copy;", "Positive", "Double", "Double", 2.5)]
    [InlineData("float number = 0.5f; double copy = number; Unit value = copy;", "Unit", "Double", "Single", 0.5f)]
    [InlineData("""string text = "abc"; var copy = text; Letters value = copy;""", "Letters", "String", "String", "abc")]
    [InlineData("""string number = "123"; var copy = number; NotLetters value = copy;""", "NotLetters", "String", "String", "123")]
    [InlineData("float number = 0.1f; double copy = number; Tenth value = copy;", "Tenth", "Double", "Single", 0.1f)]
    public void ACopyPreservesItsWrittenSourceAndTheRefinedDestination(
        string statement, string name, string baseType, string sourceType, object literal)
    {
        var f = ValueFixture();
        var refined = RegisterRefinement(f, name, baseType);
        var block = Bind(f, statement);
        var source = Assert.IsType<LocalDeclarationStatement>(block.Statements[0]);
        var copy = Assert.IsType<LocalDeclarationStatement>(block.Statements[1]);
        var value = Assert.IsType<LocalDeclarationStatement>(block.Statements[2]);

        Assert.Same(f.Built.Type(sourceType), source.Local.Type);
        AssertValue(source.Initializer, source.Local.Type, literal);
        Assert.Same(f.Built.Type(baseType), copy.Local.Type);
        Assert.Same(source.Local, Assert.IsType<LocalReferenceExpression>(copy.Initializer).Local);
        Assert.Same(refined, value.Local.Type);
        Assert.Same(copy.Local, Assert.IsType<LocalReferenceExpression>(value.Initializer).Local);
    }

    [Theory]
    [InlineData("Positive first = 2.5; Positive value = first;", "Positive", "Double", 2.5)]
    [InlineData("""Letters first = "abc"; Letters value = first;""", "Letters", "String", "abc")]
    [InlineData("""NotLetters first = "123"; NotLetters value = first;""", "NotLetters", "String", "123")]
    public void ACopyBetweenRefinedLocalsUsesTheSameRegisteredType(string statement, string name, string baseType, object literal)
    {
        var f = ValueFixture();
        var refined = RegisterRefinement(f, name, baseType);
        var block = Bind(f, statement);
        var first = Assert.IsType<LocalDeclarationStatement>(block.Statements[0]);
        var second = Assert.IsType<LocalDeclarationStatement>(block.Statements[1]);
        var read = Assert.IsType<LocalReferenceExpression>(second.Initializer);

        AssertValue(first.Initializer, refined.BaseType, literal);
        Assert.Same(refined, first.Local.Type);
        Assert.Same(refined, second.Local.Type);
        Assert.Same(refined, read.Type);
        Assert.Same(first.Local, read.Local);
    }

    [Theory]
    [InlineData("double number = 0.5; if(flag) { number = 0.5; } Unit value = number;", 0.5, false)]
    [InlineData("double number = 0.5; if(flag) { number = -0.75; } Unit value = number;", 0.75, true)]
    public void ARealBranchRetainsItsAssignmentAndRefinedDestination(string statements, double written, bool negated)
    {
        var f = ValueFixture();
        var refined = RegisterRefinement(f, "Unit", "Double");
        var flag = Assert.IsType<LocalReferenceExpression>(f.Local("flag", f.Built.Type("Boolean")));
        var block = Bind(f, statements);
        var storage = Assert.IsType<LocalDeclarationStatement>(block.Statements[0]);
        var branch = Assert.IsType<IfStatement>(block.Statements[1]);
        var write = Assert.IsType<ExpressionStatement>(Assert.Single(branch.ThenBranch.Statements));
        var assignment = Assert.IsType<AssignmentExpression>(write.Expression);
        var value = Assert.IsType<LocalDeclarationStatement>(block.Statements[2]);

        AssertValue(storage.Initializer, refined.BaseType, 0.5);
        Assert.Same(flag.Local, Assert.IsType<LocalReferenceExpression>(branch.Condition).Local);
        Assert.Same(storage.Local, Assert.IsType<LocalReferenceExpression>(assignment.Target).Local);
        AssertValue(assignment.Value, refined.BaseType, written, negated);
        Assert.Same(refined, value.Local.Type);
        Assert.Same(storage.Local, Assert.IsType<LocalReferenceExpression>(value.Initializer).Local);
    }

    [Theory]
    [InlineData("double number = 2.5; number = -1.0; Positive value = number;", false)]
    [InlineData("double number = 2.5; var write = () => { number = -1.0; }; write(); Positive value = number;", true)]
    public void AWriteTargetsTheStorageReadByTheRefinedLocal(string statements, bool captured)
    {
        var f = ValueFixture();
        var refined = RegisterRefinement(f, "Positive", "Double");
        var block = Bind(f, statements);
        var storage = Assert.IsType<LocalDeclarationStatement>(block.Statements[0]);
        var value = Assert.IsType<LocalDeclarationStatement>(block.Statements[^1]);
        var write = block.Statements[1];
        if(captured)
        {
            var writer = Assert.IsType<LocalDeclarationStatement>(write);
            var lambda = Assert.IsType<LambdaExpression>(writer.Initializer);
            var call = Assert.IsType<InvocationExpression>(Assert.IsType<ExpressionStatement>(block.Statements[2]).Expression);
            Assert.Same(writer.Local, Assert.IsType<LocalReferenceExpression>(call.Receiver).Local);
            write = Assert.Single(Assert.IsType<Block>(lambda.Body).Statements);
        }

        var assignment = Assert.IsType<AssignmentExpression>(Assert.IsType<ExpressionStatement>(write).Expression);
        AssertValue(storage.Initializer, refined.BaseType, 2.5);
        Assert.Same(storage.Local, Assert.IsType<LocalReferenceExpression>(assignment.Target).Local);
        AssertValue(assignment.Value, refined.BaseType, 1.0, negated: true);
        Assert.Same(refined, value.Local.Type);
        Assert.Same(storage.Local, Assert.IsType<LocalReferenceExpression>(value.Initializer).Local);
    }

    [Fact]
    public void AnUnknownRefinedParameterCanBeReadAtAnotherRefinement()
    {
        var f = ValueFixture();
        var positive = RegisterRefinement(f, "Positive", "Double");
        var unit = RegisterRefinement(f, "Unit", "Double");
        var function = Assert.IsType<LocalFunctionStatement>(
            Assert.Single(Bind(f, "void Forward(Positive first) { Unit value = first; }").Statements));
        var value = Assert.IsType<LocalDeclarationStatement>(Assert.Single(function.Body.Statements));
        var read = Assert.IsType<LocalReferenceExpression>(value.Initializer);

        Assert.Same(positive, Assert.Single(function.Function.ParametersList).Type);
        Assert.Same(positive, read.Type);
        Assert.Same(Assert.Single(function.Parameters), read.Local);
        Assert.Same(unit, value.Local.Type);
    }

    [Fact]
    public void APlainFunctionResultRemainsPlainWhenCopiedIntoARefinement()
    {
        var f = ValueFixture();
        var positive = RegisterRefinement(f, "Positive", "Double");
        var input = Assert.IsType<LocalReferenceExpression>(f.Local("input", positive.BaseType));
        var block = Bind(f, "double Special() { return input; } var number = Special(); Positive value = number;");
        var function = Assert.IsType<LocalFunctionStatement>(block.Statements[0]);
        var number = Assert.IsType<LocalDeclarationStatement>(block.Statements[1]);
        var call = Assert.IsType<InvocationExpression>(number.Initializer);
        var value = Assert.IsType<LocalDeclarationStatement>(block.Statements[2]);
        var returned = Assert.IsType<ReturnStatement>(Assert.Single(function.Body.Statements));

        Assert.Same(input.Local, Assert.IsType<LocalReferenceExpression>(returned.Value).Local);
        Assert.Same(input.Type, returned.TargetType);
        Assert.Same(function.Function, call.Method);
        Assert.Same(input.Type, call.Type);
        Assert.Same(input.Type, number.Local.Type);
        Assert.Same(positive, value.Local.Type);
        Assert.Same(number.Local, Assert.IsType<LocalReferenceExpression>(value.Initializer).Local);
    }

    private static BindingFragments ValueFixture()
    {
        var f = new BindingFragments();
        f.Register(f.Built.Type("UInt64"));
        f.Register(f.Built.Type("Single"));
        f.Register(f.Built.Type("Decimal"));
        return f;
    }

    private static void AssertValue(Expression? expression, IMistType type, object value, bool negated = false)
    {
        if(negated)
        {
            var unary = Assert.IsType<UnaryExpression>(expression);
            Assert.Equal(UnaryOperatorKind.Negate, unary.OperatorKind);
            Assert.Same(type, unary.Type);
            expression = unary.Operand;
        }

        AssertLiteral(expression, type, type.Name == "Decimal" ? Convert.ToDecimal(value, System.Globalization.CultureInfo.InvariantCulture) : value);
    }
}