using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Contracts.Types;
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
        var lengthDeclaration = ParsedSyntax.Parse("intrinsic public pure int Length { get; }",
            MistParser.WithPositions.ParsePropertyDeclaration);
        new PropertyBuilder(f.Builder, f.Builder.Resolver, new AccessorBuilder(f.Builder)).Resolve(lengthDeclaration, text);
        var length = Assert.Single(text.PropertiesList);
        var mixed = f.Built.Interner.GetOrCreateUnionType([integer, text]);
        var dogDeclaration = ParsedSyntax.Parse("""public class Dog { public string Name = "d"; }""",
            MistParser.WithPositions.ParseTypeDeclaration);
        var dog = new ClassType("Dog", "Probe", f.Types, null, dogDeclaration);
        f.Register(dog);
        new ConcreteTypeBuilder(f.Builder, f.Builder.Resolver).Build(dog);
        MemberBinder.BindAll([dog], f.Builder);
        var name = Assert.Single(dog.FieldsList);
        var initializer = Assert.IsType<LiteralExpression>(name.Initializer);
        Assert.Same(text, initializer.Type);
        Assert.Equal("d", initializer.Value);
        var console = HandBuiltModel.Class("Console");
        var writeLine = new Method("WriteLine", f.Built.Type("Void"), [new Parameter("value", integer)],
            DeclarationFragments.Public with { IsStatic = true })
        { DeclaringType = console };
        console.MethodsList.Add(writeLine);
        f.Register(console);
        var preamble = fixture.BindBody("var flag = true; int | string mixed = 1; int[] items = [1, 2];");
        var flagDeclaration = Assert.IsType<LocalDeclarationStatement>(preamble.Statements[0]);
        var inputDeclaration = Assert.IsType<LocalDeclarationStatement>(preamble.Statements[1]);
        var itemsDeclaration = Assert.IsType<LocalDeclarationStatement>(preamble.Statements[2]);
        var flag = flagDeclaration.Local;
        var input = inputDeclaration.Local;
        var items = itemsDeclaration.Local;
        Assert.Same(f.Built.Type("Boolean"), flag.Type);
        var initialFlag = Assert.IsType<LiteralExpression>(flagDeclaration.Initializer);
        Assert.Same(flag.Type, initialFlag.Type);
        Assert.Equal(true, initialFlag.Value);
        Assert.Same(mixed, input.Type);
        assertLiteral(Assert.IsType<LiteralExpression>(inputDeclaration.Initializer), 1);
        var array = Assert.IsType<ArrayLiteralExpression>(itemsDeclaration.Initializer);
        Assert.True(array.IsTargetTyped);
        Assert.Same(integer, array.ElementType);
        var storageType = Assert.IsType<ConstructedType>(items.Type);
        var literalType = Assert.IsType<ConstructedType>(array.Type);
        Assert.Same(storageType.Definition, literalType.Definition);
        Assert.Same(integer, storageType.TypeArguments[0]);
        Assert.Same(integer, literalType.TypeArguments[0]);
        Assert.Same(integer, Assert.IsType<UnknownValueType>(storageType.TypeArguments[1]).Domain);
        Assert.Equal(2L, Assert.IsType<LiftedType>(literalType.TypeArguments[1]).Value);
        Assert.Collection(array.Elements, element => assertLiteral(element, 1), element => assertLiteral(element, 2));
        var syntax = ParsedSyntax.Block("{ " + statements + " }");
        var block = BodyBinder.BindStatementList(syntax, syntax.Statements, f.Scope, f.Binding, f.Builder);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
        var nodes = BodyWalker.DescendantsAndSelf(block).ToList();
        Assert.DoesNotContain(nodes.OfType<Expression>(), expression => expression.Type is ErrorType);

        switch(shape)
        {
            case "if":
                var branch = Assert.Single(nodes.OfType<IfStatement>());
                Assert.Same(flag, Assert.IsType<LocalReferenceExpression>(branch.Condition).Local);
                var left = Assert.IsType<AssignmentExpression>(Assert.IsType<ExpressionStatement>(Assert.Single(branch.ThenBranch.Statements)).Expression);
                var right = Assert.IsType<AssignmentExpression>(Assert.IsType<ExpressionStatement>(Assert.Single(Assert.IsType<Block>(branch.ElseBranch).Statements)).Expression);
                var storage = Assert.IsType<LocalDeclarationStatement>(block.Statements[0]);
                Assert.Null(storage.Initializer);
                var location = storage.Local;
                Assert.Same(integer, location.Type);
                Assert.Same(location, Assert.IsType<LocalReferenceExpression>(left.Target).Local);
                Assert.Same(location, Assert.IsType<LocalReferenceExpression>(right.Target).Local);
                writeLineReads(Assert.IsType<ExpressionStatement>(block.Statements[^1]).Expression, location);
                assertLiteral(left.Value, 1);
                assertLiteral(right.Value, 2);
                break;
            case "return":
                var early = Assert.IsType<IfStatement>(block.Statements[0]);
                Assert.Same(flag, Assert.IsType<LocalReferenceExpression>(early.Condition).Local);
                Assert.Null(Assert.IsType<ReturnStatement>(Assert.Single(early.ThenBranch.Statements)).Value);
                Assert.Null(early.ElseBranch);
                assertPrintLiteral(block.Statements[1], 41);
                Assert.Null(Assert.IsType<ReturnStatement>(block.Statements[2]).Value);
                assertPrintLiteral(block.Statements[3], 42);
                break;
            case "constant while":
                var loop = Assert.Single(nodes.OfType<WhileStatement>());
                var condition = Assert.IsType<LiteralExpression>(loop.Condition);
                Assert.Equal(true, condition.Value);
                Assert.Same(f.Built.Type("Boolean"), condition.Type);
                var slot = Assert.IsType<LocalDeclarationStatement>(block.Statements[0]);
                Assert.Null(slot.Initializer);
                var write = Assert.IsType<AssignmentExpression>(Assert.IsType<ExpressionStatement>(loop.Body.Statements[0]).Expression);
                Assert.Same(slot.Local, Assert.IsType<LocalReferenceExpression>(write.Target).Local);
                assertLiteral(write.Value, 1);
                _ = Assert.IsType<BreakStatement>(loop.Body.Statements[1]);
                writeLineReads(Assert.IsType<ExpressionStatement>(block.Statements[^1]).Expression, slot.Local);
                break;
            case "and":
                var and = Assert.Single(nodes.OfType<BinaryExpression>());
                Assert.Equal(BinaryOperatorKind.LogicalAnd, and.OperatorKind);
                Assert.Same(flag, Assert.IsType<LocalReferenceExpression>(and.Left).Local);
                var test = Assert.IsType<IsPatternExpression>(and.Right);
                Assert.Same(input, Assert.IsType<LocalReferenceExpression>(test.Scrutinee).Local);
                assertTypePattern(test.Pattern, integer);
                break;
            case "switch":
                var choice = Assert.Single(nodes.OfType<SwitchExpression>());
                Assert.Same(input, Assert.IsType<LocalReferenceExpression>(choice.Scrutinee).Local);
                Assert.Same(integer, choice.Type);
                Assert.Equal(3, choice.Arms.Count);
                assertTypePattern(choice.Arms[0].Pattern, integer);
                assertTypePattern(choice.Arms[1].Pattern, text);
                _ = Assert.IsType<CatchAllPattern>(choice.Arms[2].Pattern);
                var guard = Assert.IsType<BinaryExpression>(choice.Arms[0].Guard);
                Assert.Equal(BinaryOperatorKind.GreaterThan, guard.OperatorKind);
                Assert.Same(choice.Arms[0].Pattern.Binding, Assert.IsType<LocalReferenceExpression>(guard.Left).Local);
                assertLiteral(guard.Right, 0);
                Assert.Same(choice.Arms[0].Pattern.Binding, Assert.IsType<LocalReferenceExpression>(choice.Arms[0].Result).Local);
                var stringLength = Assert.IsType<MemberAccessExpression>(choice.Arms[1].Result);
                Assert.Same(choice.Arms[1].Pattern.Binding, Assert.IsType<LocalReferenceExpression>(stringLength.Receiver).Local);
                Assert.Same(text, stringLength.Receiver.Type);
                Assert.Same(integer, stringLength.Type);
                var propertyResult = Assert.IsType<PropertyResult>(stringLength.Member);
                Assert.Same(length, propertyResult.Property);
                Assert.Same(text, length.DeclaringType);
                Assert.True(length.Modifiers.IsIntrinsic);
                Assert.True(length.Modifiers.IsPure);
                Assert.True(length.Getter?.IsAuto);
                Assert.Null(length.Setter);
                assertLiteral(choice.Arms[2].Result, 0);
                break;
            case "coalesce":
                var coalescing = Assert.Single(nodes.OfType<CoalesceExpression>());
                Assert.Same(integer, coalescing.Type);
                var optional = Assert.IsType<LocalDeclarationStatement>(block.Statements[0]);
                Assert.Same(integer, OptionalUnion.InnerType(optional.Local.Type));
                Assert.Equal(VoidReading.Absence, Assert.IsType<VoidLiteralExpression>(optional.Initializer).Reading);
                Assert.Same(optional.Local, Assert.IsType<LocalReferenceExpression>(coalescing.Left).Local);
                assertLiteral(coalescing.Right, 1);
                break;
            case "foreach":
                var each = Assert.Single(nodes.OfType<ForEachStatement>());
                Assert.True(each.Variable.IsIterationVariable);
                Assert.Same(integer, each.Variable.Type);
                var outer = Assert.Single(nodes.OfType<WhileStatement>());
                Assert.Same(flag, Assert.IsType<LocalReferenceExpression>(outer.Condition).Local);
                Assert.Same(each, outer.Body.Statements[0]);
                Assert.Same(items, Assert.IsType<LocalReferenceExpression>(each.Collection).Local);
                var inner = Assert.IsType<IfStatement>(Assert.Single(each.Body.Statements));
                var conditionOfEach = Assert.IsType<BinaryExpression>(inner.Condition);
                Assert.Equal(BinaryOperatorKind.GreaterThan, conditionOfEach.OperatorKind);
                Assert.Same(each.Variable, Assert.IsType<LocalReferenceExpression>(conditionOfEach.Left).Local);
                assertLiteral(conditionOfEach.Right, 1);
                _ = Assert.IsType<BreakStatement>(Assert.Single(inner.ThenBranch.Statements));
                var finish = Assert.IsType<AssignmentExpression>(Assert.IsType<ExpressionStatement>(outer.Body.Statements[1]).Expression);
                Assert.Same(flag, Assert.IsType<LocalReferenceExpression>(finish.Target).Local);
                var falsity = Assert.IsType<LiteralExpression>(finish.Value);
                Assert.Same(flag.Type, falsity.Type);
                Assert.Equal(false, falsity.Value);
                break;
            case "for":
                var counted = Assert.Single(nodes.OfType<ForStatement>());
                var declared = Assert.IsType<LocalDeclarationStatement>(counted.Initializer);
                Assert.Same(integer, declared.Local.Type);
                assertLiteral(Assert.IsType<LiteralExpression>(declared.Initializer), 0);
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
                assertNestedBody(Assert.IsType<Block>(lambda.Body), Assert.Single(lambda.Parameters), BinaryOperatorKind.Add, 1);
                var lambdaLocal = Assert.IsType<LocalDeclarationStatement>(block.Statements[0]);
                Assert.Same(lambda.Type, lambdaLocal.Local.Type);
                var lambdaCall = assertNestedCall(block.Statements[1]);
                Assert.Null(lambdaCall.Method);
                Assert.Same(lambdaLocal.Local, Assert.IsType<LocalReferenceExpression>(lambdaCall.Receiver).Local);
                break;
            case "function":
                var function = Assert.Single(nodes.OfType<LocalFunctionStatement>());
                assertNestedBody(function.Body, Assert.Single(function.Parameters), BinaryOperatorKind.Multiply, 2);
                Assert.Same(function.Function, assertNestedCall(block.Statements[1]).Method);
                break;
            case "type pattern":
                var pattern = Assert.Single(nodes.OfType<TypeTestPattern>());
                var matched = Assert.IsType<IfStatement>(block.Statements[0]);
                Assert.True(matched.ConditionBinds);
                Assert.Same(input, Assert.IsType<LocalReferenceExpression>(Assert.IsType<IsPatternExpression>(matched.Condition).Scrutinee).Local);
                writeLineReads(Assert.IsType<ExpressionStatement>(Assert.Single(matched.ThenBranch.Statements)).Expression, pattern.Binding);
                assertPrintLiteral(Assert.Single(Assert.IsType<Block>(matched.ElseBranch).Statements), 42);
                assertTypePattern(pattern, integer);
                break;
            default:
                var property = Assert.Single(nodes.OfType<PropertyPattern>());
                Assert.Equal(shape == "explicit property", property.TypeTest is not null);
                Assert.Same(dog, property.NarrowedType);
                Assert.Same(dog.FieldsList[0], Assert.IsType<FieldResult>(Assert.Single(property.Subpatterns).Member).Field);
                var propertyBranch = Assert.IsType<IfStatement>(block.Statements[1]);
                var source = Assert.IsType<LocalDeclarationStatement>(block.Statements[0]);
                Assert.True(propertyBranch.ConditionBinds);
                var construction = Assert.IsType<NewExpression>(source.Initializer);
                Assert.Same(dog, construction.Type);
                Assert.Null(construction.Constructor);
                Assert.Empty(construction.Arguments);
                var match = Assert.IsType<IsPatternExpression>(propertyBranch.Condition);
                Assert.Same(source.Local, Assert.IsType<LocalReferenceExpression>(match.Scrutinee).Local);
                Assert.Same(property, match.Pattern);
                Assert.Collection(propertyBranch.ThenBranch.Statements,
                    statement => assertPatternRead(statement, "kept", dog, property.Binding),
                    statement => assertPatternRead(statement, "piece", text, Assert.Single(property.Subpatterns).Pattern.Binding));
                var failure = Assert.IsType<LocalDeclarationStatement>(Assert.Single(Assert.IsType<Block>(propertyBranch.ElseBranch).Statements));
                Assert.Equal("failed", failure.Local.Name);
                Assert.Same(integer, failure.Local.Type);
                assertLiteral(Assert.IsType<LiteralExpression>(failure.Initializer), 42);
                break;
        }

        void assertPrint(InvocationExpression print)
        {
            Assert.Same(writeLine, print.Method);
            Assert.Same(f.Built.Type("Void"), print.Type);
            Assert.Same(integer, Assert.Single(print.ParameterTypes!));
            var callee = Assert.IsType<MemberAccessExpression>(print.Receiver);
            Assert.Same(console, Assert.IsType<TypeReferenceExpression>(callee.Receiver).ReferencedType);
            Assert.Equal(writeLine.Name, callee.MemberName);
        }

        void writeLineReads(Expression expression, LocalVariable? storage)
        {
            var print = Assert.IsType<InvocationExpression>(expression);
            assertPrint(print);
            var read = Assert.IsType<LocalReferenceExpression>(Assert.Single(print.Arguments));
            Assert.Same(storage, read.Local);
            Assert.Same(integer, read.Type);
        }

        void assertTypePattern(Pattern pattern, IMistType type)
        {
            var bound = Assert.IsType<TypeTestPattern>(pattern);
            Assert.Same(type, bound.NarrowedType);
            Assert.Same(type, bound.Constituent);
            Assert.Same(mixed, bound.UnionInput);
            Assert.NotNull(bound.Binding);
            Assert.Same(type, bound.Binding.Type);
        }

        void assertLiteral(Expression expression, int expected)
        {
            var literal = Assert.IsType<LiteralExpression>(expression);
            Assert.Same(integer, literal.Type);
            Assert.Equal(expected, literal.Value);
        }

        void assertPrintLiteral(Statement statement, int expected)
        {
            var print = Assert.IsType<InvocationExpression>(Assert.IsType<ExpressionStatement>(statement).Expression);
            assertPrint(print);
            assertLiteral(Assert.Single(print.Arguments), expected);
        }

        InvocationExpression assertNestedCall(Statement statement)
        {
            var print = Assert.IsType<InvocationExpression>(Assert.IsType<ExpressionStatement>(statement).Expression);
            assertPrint(print);
            var call = Assert.IsType<InvocationExpression>(Assert.Single(print.Arguments));
            Assert.Same(integer, call.Type);
            assertLiteral(Assert.Single(call.Arguments), 1);
            return call;
        }

        void assertNestedBody(Block body, LocalVariable parameter, BinaryOperatorKind kind, int constant)
        {
            Assert.Same(integer, parameter.Type);
            var local = Assert.IsType<LocalDeclarationStatement>(body.Statements[0]);
            Assert.Same(integer, local.Local.Type);
            var operation = Assert.IsType<BinaryExpression>(local.Initializer);
            Assert.Equal(kind, operation.OperatorKind);
            Assert.Same(integer, operation.Type);
            Assert.Same(parameter, Assert.IsType<LocalReferenceExpression>(operation.Left).Local);
            assertLiteral(operation.Right, constant);
            var result = Assert.IsType<ReturnStatement>(body.Statements[1]);
            Assert.Same(integer, result.TargetType);
            Assert.Same(local.Local, Assert.IsType<LocalReferenceExpression>(result.Value).Local);
        }

        static void assertPatternRead(Statement statement, string name, IMistType type, LocalVariable? binding)
        {
            var declaration = Assert.IsType<LocalDeclarationStatement>(statement);
            var read = Assert.IsType<LocalReferenceExpression>(declaration.Initializer);
            Assert.Equal(name, declaration.Local.Name);
            Assert.Same(type, declaration.Local.Type);
            Assert.Same(type, read.Type);
            Assert.Same(binding, read.Local);
        }
    }
}