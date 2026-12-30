using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class FlowInputBindingTests
{
    [Theory]
    [InlineData("int x; if(flag) { x = 1; } else { x = 2; } Console.WriteLine(x);", "if")]
    [InlineData("if(flag) { return; } Console.WriteLine(41); return; Console.WriteLine(42);", "return")]
    [InlineData("int x; while(true) { x = 1; break; } Console.WriteLine(x);", "constant while")]
    [InlineData("var n = flag && mixed is int k;", "and")]
    [InlineData("int r = mixed switch { int i when i > 0 => i, string s => s.Length, _ => 0 };", "switch")]
    [InlineData("int | void o = void; var v = o ?? 1;", "coalesce")]
    [InlineData("while(flag) { foreach(var item in items) { if(item > 1) { break; } } flag = false; }", "foreach")]
    [InlineData("for(var i = 0; i < 2; i = i + 1) { Console.WriteLine(i); }", "for")]
    [InlineData("func<int, int> f = y => { int z = y + 1; return z; }; Console.WriteLine(f(1));", "lambda")]
    [InlineData("int Twice(int x) { int z = x * 2; return z; } Console.WriteLine(Twice(1));", "function")]
    [InlineData("if(mixed is int k) { Console.WriteLine(k); } else { Console.WriteLine(42); }", "type pattern")]
    [InlineData("unknown value = new Dog(); if(value is Dog { Name: var part } whole) { var kept = whole; var piece = part; } else { var failed = 42; }", "explicit property")]
    [InlineData("Dog? value = new Dog(); if(value is { Name: var part } whole) { var kept = whole; var piece = part; } else { var failed = 42; }", "optional property")]
    public void BinderPreservesEvaluationAndPatternInputs(string statements, string shape)
    {
        var fixture = new IntrinsicIndexBindingTests.Fixture();
        var f = fixture.Fragments;
        var integer = fixture.Integer;
        var text = fixture.String;
        var length = new Property("Length", integer, DeclarationFragments.Public with { IsIntrinsic = true })
        {
            DeclaringType = text,
            Getter = new PropertyAccessor { IsAuto = true },
        };
        text.PropertiesList.Add(length);
        var mixed = f.Built.Interner.GetOrCreateUnionType([integer, text]);
        var dog = HandBuiltModel.Class("Dog");
        dog.FieldsList.Add(new Field("Name", text, default, DeclarationFragments.Public) { DeclaringType = dog });
        dog.ConstructorsList.Add(new Constructor("Dog", dog, [], DeclarationFragments.Public) { DeclaringType = dog });
        f.Register(dog);
        var console = HandBuiltModel.Class("Console");
        var writeLine = new Method("WriteLine", f.Built.Type("Void"), [new Parameter("value", integer)],
            DeclarationFragments.Public with { IsStatic = true })
        { DeclaringType = console };
        console.MethodsList.Add(writeLine);
        f.Register(console);
        var input = Assert.IsType<LocalReferenceExpression>(f.Local("mixed", mixed));
        var flag = Assert.IsType<LocalReferenceExpression>(f.Local("flag", f.Built.Type("Boolean")));
        var array = f.Built.Type("Array<,>");
        var items = Assert.IsType<LocalReferenceExpression>(
            f.Local("items", f.Built.Interner.GetOrCreateConstructedType(array, [integer, new LiftedType(integer, 2)])));
        var syntax = ParsedSyntax.Block("{ " + statements + " }");
        var block = BodyBinder.BindStatementList(syntax, syntax.Statements, f.Scope, f.Binding, f.Builder);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
        var nodes = BodyWalker.DescendantsAndSelf(block).ToList();
        Assert.DoesNotContain(nodes.OfType<Expression>(), expression => expression.Type is ErrorType);

        switch(shape)
        {
            case "if":
                var branch = Assert.Single(nodes.OfType<IfStatement>());
                var left = Assert.IsType<AssignmentExpression>(Assert.IsType<ExpressionStatement>(Assert.Single(branch.ThenBranch.Statements)).Expression);
                var right = Assert.IsType<AssignmentExpression>(Assert.IsType<ExpressionStatement>(Assert.Single(Assert.IsType<Block>(branch.ElseBranch).Statements)).Expression);
                var location = Assert.IsType<LocalDeclarationStatement>(block.Statements[0]).Local;
                Assert.Same(location, Assert.IsType<LocalReferenceExpression>(left.Target).Local);
                Assert.Same(location, Assert.IsType<LocalReferenceExpression>(right.Target).Local);
                writeLineReads(Assert.IsType<ExpressionStatement>(block.Statements[^1]).Expression, location);
                assertLiteral(left.Value, 1);
                assertLiteral(right.Value, 2);
                break;
            case "return":
                Assert.Equal(2, nodes.OfType<ReturnStatement>().Count());
                var calls = nodes.OfType<InvocationExpression>().ToList();
                Assert.Collection(calls,
                    call => assertLiteral(Assert.Single(call.Arguments), 41),
                    call => assertLiteral(Assert.Single(call.Arguments), 42));
                break;
            case "constant while":
                var loop = Assert.Single(nodes.OfType<WhileStatement>());
                var condition = Assert.IsType<LiteralExpression>(loop.Condition);
                Assert.Equal(true, condition.Value);
                Assert.Same(f.Built.Type("Boolean"), condition.Type);
                _ = Assert.Single(loop.Body.Statements.OfType<BreakStatement>());
                writeLineReads(Assert.IsType<ExpressionStatement>(block.Statements[^1]).Expression,
                    Assert.IsType<LocalDeclarationStatement>(block.Statements[0]).Local);
                break;
            case "and":
                var and = Assert.Single(nodes.OfType<BinaryExpression>());
                Assert.Equal(BinaryOperatorKind.LogicalAnd, and.OperatorKind);
                Assert.Same(flag.Local, Assert.IsType<LocalReferenceExpression>(and.Left).Local);
                var test = Assert.IsType<IsPatternExpression>(and.Right);
                Assert.Same(input.Local, Assert.IsType<LocalReferenceExpression>(test.Scrutinee).Local);
                var binding = Assert.IsType<TypeTestPattern>(test.Pattern).Binding;
                Assert.NotNull(binding);
                Assert.Same(integer, binding.Type);
                break;
            case "switch":
                var choice = Assert.Single(nodes.OfType<SwitchExpression>());
                Assert.Equal(3, choice.Arms.Count);
                var guard = Assert.IsType<BinaryExpression>(choice.Arms[0].Guard);
                Assert.Equal(BinaryOperatorKind.GreaterThan, guard.OperatorKind);
                Assert.Same(choice.Arms[0].Pattern.Binding, Assert.IsType<LocalReferenceExpression>(guard.Left).Local);
                assertLiteral(guard.Right, 0);
                Assert.Same(choice.Arms[0].Pattern.Binding, Assert.IsType<LocalReferenceExpression>(choice.Arms[0].Result).Local);
                var stringLength = Assert.IsType<MemberAccessExpression>(choice.Arms[1].Result);
                Assert.Same(choice.Arms[1].Pattern.Binding, Assert.IsType<LocalReferenceExpression>(stringLength.Receiver).Local);
                Assert.Same(length, Assert.IsType<PropertyResult>(stringLength.Member).Property);
                assertLiteral(choice.Arms[2].Result, 0);
                break;
            case "coalesce":
                var coalescing = Assert.Single(nodes.OfType<CoalesceExpression>());
                Assert.Same(integer, coalescing.Type);
                var storage = Assert.IsType<LocalDeclarationStatement>(block.Statements[0]);
                Assert.Equal(VoidReading.Absence, Assert.IsType<VoidLiteralExpression>(storage.Initializer).Reading);
                Assert.Same(storage.Local, Assert.IsType<LocalReferenceExpression>(coalescing.Left).Local);
                assertLiteral(coalescing.Right, 1);
                break;
            case "foreach":
                var each = Assert.Single(nodes.OfType<ForEachStatement>());
                Assert.True(each.Variable.IsIterationVariable);
                var outer = Assert.Single(nodes.OfType<WhileStatement>());
                Assert.Same(flag.Local, Assert.IsType<LocalReferenceExpression>(outer.Condition).Local);
                Assert.Same(each, outer.Body.Statements[0]);
                Assert.Same(items.Local, Assert.IsType<LocalReferenceExpression>(each.Collection).Local);
                var conditionOfEach = Assert.IsType<BinaryExpression>(Assert.IsType<IfStatement>(Assert.Single(each.Body.Statements)).Condition);
                Assert.Equal(BinaryOperatorKind.GreaterThan, conditionOfEach.OperatorKind);
                Assert.Same(each.Variable, Assert.IsType<LocalReferenceExpression>(conditionOfEach.Left).Local);
                assertLiteral(conditionOfEach.Right, 1);
                _ = Assert.Single(nodes.OfType<BreakStatement>());
                break;
            case "for":
                var counted = Assert.Single(nodes.OfType<ForStatement>());
                var declared = Assert.IsType<LocalDeclarationStatement>(counted.Initializer);
                var step = Assert.IsType<AssignmentExpression>(counted.Iterator);
                Assert.Same(declared.Local, Assert.IsType<LocalReferenceExpression>(step.Target).Local);
                var conditionOfFor = Assert.IsType<BinaryExpression>(counted.Condition);
                Assert.Equal(BinaryOperatorKind.LessThan, conditionOfFor.OperatorKind);
                Assert.Same(declared.Local, Assert.IsType<LocalReferenceExpression>(conditionOfFor.Left).Local);
                assertLiteral(conditionOfFor.Right, 2);
                var next = Assert.IsType<BinaryExpression>(step.Value);
                Assert.Equal(BinaryOperatorKind.Add, next.OperatorKind);
                Assert.Same(declared.Local, Assert.IsType<LocalReferenceExpression>(next.Left).Local);
                assertLiteral(next.Right, 1);
                writeLineReads(Assert.IsType<ExpressionStatement>(Assert.Single(counted.Body.Statements)).Expression, declared.Local);
                break;
            case "lambda":
                var lambda = Assert.Single(nodes.OfType<LambdaExpression>());
                Assert.Contains(BodyWalker.DescendantsAndSelf(lambda.Body!), node =>
                    node is LocalReferenceExpression read && ReferenceEquals(read.Local, Assert.Single(lambda.Parameters)));
                break;
            case "function":
                var function = Assert.Single(nodes.OfType<LocalFunctionStatement>());
                Assert.Contains(BodyWalker.DescendantsAndSelf(function.Body), node =>
                    node is LocalReferenceExpression read && ReferenceEquals(read.Local, Assert.Single(function.Parameters)));
                Assert.Same(function.Function, Assert.Single(nodes.OfType<InvocationExpression>(), call => call.Method != writeLine).Method);
                break;
            case "type pattern":
                var pattern = Assert.Single(nodes.OfType<TypeTestPattern>());
                var matched = Assert.IsType<IfStatement>(block.Statements[0]);
                writeLineReads(Assert.IsType<ExpressionStatement>(Assert.Single(matched.ThenBranch.Statements)).Expression, pattern.Binding);
                Assert.Same(integer, pattern.NarrowedType);
                break;
            default:
                var property = Assert.Single(nodes.OfType<PropertyPattern>());
                Assert.Equal(shape == "explicit property", property.TypeTest is not null);
                Assert.Same(dog, property.NarrowedType);
                Assert.Same(dog.FieldsList[0], Assert.IsType<FieldResult>(Assert.Single(property.Subpatterns).Member).Field);
                Assert.Contains(nodes.OfType<LocalReferenceExpression>(), read => ReferenceEquals(read.Local, property.Binding));
                Assert.Contains(nodes.OfType<LocalReferenceExpression>(), read => ReferenceEquals(read.Local, Assert.Single(property.Subpatterns).Pattern.Binding));
                break;
        }

        void writeLineReads(Expression expression, LocalVariable? storage)
        {
            var print = Assert.IsType<InvocationExpression>(expression);
            Assert.Same(writeLine, print.Method);
            var read = Assert.IsType<LocalReferenceExpression>(Assert.Single(print.Arguments));
            Assert.Same(storage, read.Local);
            Assert.Same(integer, read.Type);
        }

        void assertLiteral(Expression expression, int expected)
        {
            var literal = Assert.IsType<LiteralExpression>(expression);
            Assert.Same(integer, literal.Type);
            Assert.Equal(expected, literal.Value);
        }
    }
}