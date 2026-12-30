using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class FlowInputBindingTests
{
    [Theory]
    [InlineData("int x; if(flag) { x = 1; } else { x = 2; } var held = x;", "if")]
    [InlineData("if(flag) { return; } var first = 41; return; var second = 42;", "return")]
    [InlineData("int x; while(true) { x = 1; break; } var held = x;", "constant while")]
    [InlineData("var n = flag && mixed is int k;", "and")]
    [InlineData("int r = mixed switch { int i when i > 0 => i, string s => s.Length, _ => 0 };", "switch")]
    [InlineData("int | void o = void; var v = o ?? 1;", "coalesce")]
    [InlineData("while(flag) { foreach(var item in items) { if(item > 1) { break; } } flag = false; }", "foreach")]
    [InlineData("for(var i = 0; i < 2; i = i + 1) { var each = i; }", "for")]
    [InlineData("func<int, int> f = y => { int z = y + 1; return z; }; var output = f(1);", "lambda")]
    [InlineData("int Twice(int x) { int z = x * 2; return z; } var output = Twice(1);", "function")]
    [InlineData("if(mixed is int k) { var kept = k; } else { var failed = 42; }", "type pattern")]
    [InlineData("if(value is Dog { Name: var part } whole) { var kept = whole; var piece = part; } else { var failed = 42; }", "explicit property")]
    [InlineData("if(optional is { Name: var part } whole) { var kept = whole; var piece = part; } else { var failed = 42; }", "optional property")]
    public void BinderPreservesEvaluationAndPatternInputs(string statements, string shape)
    {
        var fixture = new IntrinsicIndexBindingTests.Fixture();
        var f = fixture.Fragments;
        var integer = fixture.Integer;
        var text = fixture.String;
        text.PropertiesList.Add(new Property("Length", integer, DeclarationFragments.Public with { IsIntrinsic = true })
        {
            DeclaringType = text,
            Getter = new PropertyAccessor { IsAuto = true },
        });
        var mixed = f.Built.Interner.GetOrCreateUnionType([integer, text]);
        var dog = HandBuiltModel.Class("Dog");
        dog.FieldsList.Add(new Field("Name", text, default, DeclarationFragments.Public) { DeclaringType = dog });
        f.Register(dog);
        _ = f.Local("value", UnknownType.Instance);
        _ = f.Local("optional", f.Built.Interner.GetOrCreateUnionType([dog, f.Built.Type("Void")]));
        _ = f.Local("mixed", mixed);
        _ = f.Local("flag", f.Built.Type("Boolean"));
        var array = f.Built.Type("Array<,>");
        _ = f.Local("items", f.Built.Interner.GetOrCreateConstructedType(array, [integer, new LiftedType(integer, 2)]));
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
                Assert.Same(Assert.IsType<LocalReferenceExpression>(left.Target).Local, Assert.IsType<LocalReferenceExpression>(right.Target).Local);
                break;
            case "return":
                Assert.Equal(2, nodes.OfType<ReturnStatement>().Count());
                _ = Assert.IsType<LocalDeclarationStatement>(block.Statements[^1]);
                break;
            case "constant while":
                var loop = Assert.Single(nodes.OfType<WhileStatement>());
                Assert.Equal(true, Assert.IsType<LiteralExpression>(loop.Condition).Value);
                _ = Assert.Single(loop.Body.Statements.OfType<BreakStatement>());
                break;
            case "and":
                var and = Assert.Single(nodes.OfType<BinaryExpression>());
                Assert.Equal(BinaryOperatorKind.LogicalAnd, and.OperatorKind);
                Assert.NotNull(Assert.IsType<TypeTestPattern>(Assert.IsType<IsPatternExpression>(and.Right).Pattern).Binding);
                break;
            case "switch":
                var choice = Assert.Single(nodes.OfType<SwitchExpression>());
                Assert.Equal(3, choice.Arms.Count);
                Assert.NotNull(choice.Arms[0].Guard);
                Assert.Same(choice.Arms[0].Pattern.Binding, Assert.IsType<LocalReferenceExpression>(choice.Arms[0].Result).Local);
                break;
            case "coalesce":
                var coalescing = Assert.Single(nodes.OfType<CoalesceExpression>());
                Assert.Same(integer, coalescing.Type);
                Assert.Equal(VoidReading.Absence, Assert.Single(nodes.OfType<VoidLiteralExpression>()).Reading);
                break;
            case "foreach":
                var each = Assert.Single(nodes.OfType<ForEachStatement>());
                Assert.True(each.Variable.IsIterationVariable);
                Assert.Contains(BodyWalker.DescendantsAndSelf(each.Body), node =>
                    node is LocalReferenceExpression read && ReferenceEquals(read.Local, each.Variable));
                break;
            case "for":
                var counted = Assert.Single(nodes.OfType<ForStatement>());
                var declared = Assert.IsType<LocalDeclarationStatement>(counted.Initializer);
                var step = Assert.IsType<AssignmentExpression>(counted.Iterator);
                Assert.Same(declared.Local, Assert.IsType<LocalReferenceExpression>(step.Target).Local);
                Assert.NotNull(counted.Condition);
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
                Assert.Same(function.Function, Assert.Single(nodes.OfType<InvocationExpression>()).Method);
                break;
            case "type pattern":
                var pattern = Assert.Single(nodes.OfType<TypeTestPattern>());
                Assert.Contains(nodes.OfType<LocalReferenceExpression>(), read => ReferenceEquals(read.Local, pattern.Binding));
                break;
            default:
                var property = Assert.Single(nodes.OfType<PropertyPattern>());
                Assert.Equal(shape == "explicit property", property.TypeTest is not null);
                Assert.Contains(nodes.OfType<LocalReferenceExpression>(), read => ReferenceEquals(read.Local, property.Binding));
                Assert.Contains(nodes.OfType<LocalReferenceExpression>(), read => ReferenceEquals(read.Local, Assert.Single(property.Subpatterns).Pattern.Binding));
                break;
        }
    }
}