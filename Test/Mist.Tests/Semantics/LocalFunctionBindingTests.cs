using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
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
public sealed class LocalFunctionBindingTests
{
    [Fact]
    public void ACallBindsToTheFunctionAsAMethodWithNoDeclaringType()
    {
        var f = new BindingFragments();
        var integer = f.Built.Type("Int32");
        var body = Bind("int Twice(int x) { return x * 2; } var r = Twice(2);", f);
        var function = Assert.Single(body.Statements.OfType<LocalFunctionStatement>());
        var call = Initializer<InvocationExpression>(body, "r");

        Assert.Equal("Twice", function.Function.Name);
        Assert.Null(function.Function.DeclaringType);
        AssertIntegerProduct(function, integer, 2);
        Assert.Same(function.Function, Assert.IsType<MethodReferenceExpression>(call.Receiver).Method);
        Assert.Same(function.Function, call.Method);
        Assert.Same(function.Function.ParametersList[0].Type, Assert.Single(call.ParameterTypes!));
        AssertLiteral(Assert.Single(call.Arguments), integer, 2);
    }

    [Fact]
    public void AnAsyncFunctionReturnsATaskAndASyncContextAwaitsItImplicitly()
    {
        var body = Bind("async int Fetch() { return 1; } var t = Fetch();");
        var function = Assert.Single(body.Statements.OfType<LocalFunctionStatement>());

        Assert.NotNull(TaskResult.Of(function.Function.ReturnType));
        Assert.True(Initializer<InvocationExpression>(body, "t").IsImplicit);
    }

    [Fact]
    public void AnAsyncContextHoldsTheTaskItCalls()
    {
        var body = Bind("async int Fetch() { return 1; } async int Sum() { var t = Fetch(); return await t; } var s = Sum();");
        var sum = body.Statements.OfType<LocalFunctionStatement>().Single(function => function.Function.Name == "Sum");
        var held = sum.Body.Statements.OfType<LocalDeclarationStatement>().Single();

        _ = Assert.IsType<InvocationExpression>(held.Initializer);
        Assert.True(TaskResult.IsTask(held.Local.Type));
    }

    [Fact]
    public void ACallInsideASynchronousLocalFunctionAwaitsImplicitlyAndYieldsTheResultType()
    {
        var f = new BindingFragments();
        var body = Bind("async int Fetch() { return 1; } int Doubled() { var v = Fetch(); return v * 2; } var r = Doubled();", f);
        var functions = body.Statements.OfType<LocalFunctionStatement>().ToList();
        var fetch = functions.Single(function => function.Function.Name == "Fetch");
        var doubled = functions.Single(function => function.Function.Name == "Doubled");
        var call = Initializer<InvocationExpression>(doubled.Body, "v");

        Assert.True(call.IsImplicit);
        Assert.Same(f.Built.Type("Int32"), call.Type);
        var dropped = Assert.IsType<InvocationExpression>(TaskResult.Dropped(call));
        Assert.Same(fetch.Function, dropped.Method);
        Assert.Same(doubled.Function, Initializer<InvocationExpression>(body, "r").Method);
    }

    [Fact]
    public void TheNameConvertsToAFunctionValue()
    {
        var f = new BindingFragments();
        var integer = f.Built.Type("Int32");
        var body = Bind("int Twice(int x) { return x * 2; } func<int, int> f = Twice;", f);
        var function = Assert.Single(body.Statements.OfType<LocalFunctionStatement>());
        var reference = Initializer<FunctionReferenceExpression>(body, "f");

        AssertIntegerProduct(function, integer, 2);
        Assert.Same(function.Function, reference.Method);
        Assert.Null(reference.Receiver);
        var type = Assert.IsAssignableFrom<IFunctionType>(reference.Type);
        Assert.Same(integer, Assert.Single(type.ParameterTypes));
        Assert.Same(integer, type.ReturnType);
    }

    [Fact]
    public void AParameterWhereIsTheParametersType()
    {
        var f = new BindingFragments();
        var integer = f.Built.Type("Int32");
        var body = Bind("int Half(int x) where x > 0 { return x / 2; } var h = Half(8);", f);
        var function = Assert.Single(body.Statements.OfType<LocalFunctionStatement>());
        var type = Assert.IsType<RefinedType>(Assert.Single(function.Function.ParametersList).Type);

        var parameter = Assert.Single(function.Parameters);
        Assert.Same(type, parameter.Type);
        var call = Initializer<InvocationExpression>(body, "h");
        Assert.Same(function.Function, call.Method);
        Assert.Same(type, Assert.Single(call.ParameterTypes!));
        AssertLiteral(Assert.Single(call.Arguments), integer, 8);
        var comparison = Assert.IsType<ComparisonPattern>(type.Predicate);
        Assert.Equal(ComparisonKind.GreaterThan, comparison.Kind);
        Assert.Same(integer, type.BaseType);
        AssertLiteral(comparison.Bound, integer, 0);
        var value = Assert.IsType<ReturnStatement>(Assert.Single(function.Body.Statements));
        var division = Assert.IsType<BinaryExpression>(value.Value);
        Assert.Equal(BinaryOperatorKind.Divide, division.OperatorKind);
        Assert.Same(parameter, Assert.IsType<LocalReferenceExpression>(division.Left).Local);
        AssertLiteral(division.Right, integer, 2);
    }

    [Theory]
    [InlineData("var r = Twice(2); int Twice(int x) { return x * 2; } var s = r;", "Twice", "Twice")]
    [InlineData("int Fact(int n) { if(n <= 1) { return 1; } return n * Fact(n - 1); } var r = Fact(3);", "Fact", "Fact,Fact")]
    [InlineData("bool IsEven(int n) { if(n == 0) { return true; } return IsOdd(n - 1); } bool IsOdd(int n) { if(n == 0) { return false; } return IsEven(n - 1); } var r = IsEven(2);", "IsEven,IsOdd", "IsOdd,IsEven,IsEven")]
    [InlineData("public static int Sq(int x) { return x * x; } var r = Sq(2);", "Sq", "Sq", Accessibility.Public, true)]
    [InlineData("private int Sq(int x) { return x * x; } var r = Sq(2);", "Sq", "Sq", Accessibility.Private)]
    [InlineData("static int Sq(int x) { return x * x; } var r = Sq(2);", "Sq", "Sq", Accessibility.Internal, true)]
    [InlineData("int Outer(int x) { int Inner(int y) { return y + x; } return Inner(1); } var r = Outer(1);", "Outer,Inner", "Inner,Outer")]
    [InlineData("func<int, int> g = v => { int L(int w) { return w * 3; } return L(v); }; var r = g(1);", "L", "L", null, false, true)]
    [InlineData("int Twice(int x) { func<int, int> d = y => y * x; return d(2); } var r = Twice(3);", "Twice", "Twice", null, false, true)]
    [InlineData("var n = 1; { int n(int q) { return q; } var r = n(2); } var s = n;", "n", "n")]
    public void AShapeTheSpecAdmits_BindsItsLocalFunctions(
        string statements, string functions, string calls, Accessibility? accessibility = null, bool isStatic = false, bool callsFunctionValue = false)
    {
        var f = new BindingFragments();
        var body = Bind(statements, f);
        var nodes = BodyWalker.DescendantsAndSelf(body).ToList();
        var declared = nodes.OfType<LocalFunctionStatement>().ToList();
        var invocations = nodes.OfType<InvocationExpression>().ToList();
        var selected = invocations.Where(call => call.Method is not null).ToList();
        var functionValues = invocations.Where(call => call.Method is null).ToList();
        var integer = f.Built.Type("Int32");

        Assert.DoesNotContain(nodes, node => node is ErrorExpression or UnresolvedExpression);
        Assert.Equal(functions.Split(','), declared.Select(function => function.Function.Name));
        Assert.Equal(calls.Split(','), selected.Select(call => call.Method!.Name));
        Assert.Equal(callsFunctionValue ? 1 : 0, functionValues.Count);
        foreach(var call in selected)
        {
            var function = Assert.Single(declared, statement => statement.Function == call.Method);
            var parameter = Assert.Single(function.Parameters);
            Assert.Same(integer, parameter.Type);
            Assert.Same(Assert.Single(function.Function.ParametersList), parameter.Parameter);
            Assert.Same(parameter.Type, Assert.Single(call.ParameterTypes!));
            Assert.Same(function.Function.ReturnType, call.Type);
            Assert.Same(function.Function, Assert.IsType<MethodReferenceExpression>(call.Receiver).Method);
        }

        if(accessibility is not null)
        {
            var function = Assert.Single(declared);
            var modifiers = function.Function.Modifiers;
            Assert.Equal(isStatic, modifiers.IsStatic);
            Assert.Equal(accessibility, modifiers.Accessibility);
            var parameter = Assert.Single(function.Parameters);
            Assert.Same(Assert.Single(function.Function.ParametersList), parameter.Parameter);
            var returned = Assert.IsType<ReturnStatement>(Assert.Single(function.Body.Statements));
            var product = Assert.IsType<BinaryExpression>(returned.Value);
            Assert.Equal(BinaryOperatorKind.Multiply, product.OperatorKind);
            Assert.Same(parameter.Type, product.Type);
            Assert.Same(parameter, Assert.IsType<LocalReferenceExpression>(product.Left).Local);
            Assert.Same(parameter, Assert.IsType<LocalReferenceExpression>(product.Right).Local);
            AssertLiteral(Assert.Single(Assert.Single(selected).Arguments), f.Built.Type("Int32"), 2);
        }

        switch(functions)
        {
            case "Fact":
                var factorial = Assert.Single(declared);
                var recursive = selected[0];
                AssertRecursiveBranch(factorial, integer, BinaryOperatorKind.LessThanOrEqual, 1, integer, 1);
                var multiplied = Assert.IsType<BinaryExpression>(Returned(factorial.Body));
                Assert.Equal(BinaryOperatorKind.Multiply, multiplied.OperatorKind);
                Assert.Same(integer, multiplied.Type);
                Assert.Same(Assert.Single(factorial.Parameters), Assert.IsType<LocalReferenceExpression>(multiplied.Left).Local);
                Assert.Same(recursive, multiplied.Right);
                AssertReducedArgument(factorial, recursive, integer);
                Assert.Same(selected[1], Initializer<InvocationExpression>(body, "r"));
                AssertLiteral(Assert.Single(selected[1].Arguments), integer, 3);
                break;
            case "IsEven,IsOdd":
                var boolean = f.Built.Type("Boolean");
                for(var i = 0; i < declared.Count; i++)
                {
                    AssertRecursiveBranch(declared[i], integer, BinaryOperatorKind.Equal, 0, boolean, i == 0);
                    Assert.Same(selected[i], Returned(declared[i].Body));
                    AssertReducedArgument(declared[i], selected[i], integer);
                }

                Assert.Same(selected[2], Initializer<InvocationExpression>(body, "r"));
                AssertLiteral(Assert.Single(selected[2].Arguments), integer, 2);
                break;
            case "Outer,Inner":
                var outer = declared[0];
                var inner = declared[1];
                Assert.False(inner.Function.Modifiers.IsStatic);
                Assert.Same(inner, outer.Body.Statements[0]);
                var sum = Assert.IsType<BinaryExpression>(Returned(inner.Body));
                Assert.Equal(BinaryOperatorKind.Add, sum.OperatorKind);
                Assert.Same(integer, sum.Type);
                Assert.Same(Assert.Single(inner.Parameters), Assert.IsType<LocalReferenceExpression>(sum.Left).Local);
                Assert.Same(Assert.Single(outer.Parameters), Assert.IsType<LocalReferenceExpression>(sum.Right).Local);
                Assert.Same(selected[0], Returned(outer.Body));
                Assert.Same(selected[1], Initializer<InvocationExpression>(body, "r"));
                Assert.All(selected, call => AssertLiteral(Assert.Single(call.Arguments), integer, 1));
                break;
            case "L":
                var g = Assert.IsType<LocalDeclarationStatement>(body.Statements[0]);
                var lambda = Assert.IsType<LambdaExpression>(g.Initializer);
                Assert.Same(g.Local.Type, lambda.Type);
                Assert.True(lambda.IsTargetTyped);
                Assert.False(lambda.IsStatic);
                var v = Assert.Single(lambda.Parameters);
                Assert.Equal("v", v.Name);
                Assert.Same(integer, v.Type);
                var lambdaBody = Assert.IsType<Block>(lambda.Body);
                var l = Assert.Single(declared);
                Assert.Same(l, lambdaBody.Statements[0]);
                var product = Assert.IsType<BinaryExpression>(Returned(l.Body));
                Assert.Equal(BinaryOperatorKind.Multiply, product.OperatorKind);
                Assert.Same(integer, product.Type);
                Assert.Same(Assert.Single(l.Parameters), Assert.IsType<LocalReferenceExpression>(product.Left).Local);
                AssertLiteral(product.Right, integer, 3);
                var nestedCall = Assert.Single(selected);
                Assert.Same(nestedCall, Returned(lambdaBody));
                Assert.Same(v, Assert.IsType<LocalReferenceExpression>(Assert.Single(nestedCall.Arguments)).Local);
                AssertFunctionValueCall(Assert.Single(functionValues), g.Local, integer, 1);
                Assert.Same(functionValues[0], Initializer<InvocationExpression>(body, "r"));
                break;
            case "Twice" when callsFunctionValue:
                var twice = Assert.Single(declared);
                var d = Assert.IsType<LocalDeclarationStatement>(twice.Body.Statements[0]);
                var innerLambda = Assert.IsType<LambdaExpression>(d.Initializer);
                var multiplication = Assert.IsType<BinaryExpression>(innerLambda.Result);
                Assert.Equal(BinaryOperatorKind.Multiply, multiplication.OperatorKind);
                Assert.Same(integer, multiplication.Type);
                Assert.Same(Assert.Single(innerLambda.Parameters), Assert.IsType<LocalReferenceExpression>(multiplication.Left).Local);
                Assert.Same(Assert.Single(twice.Parameters), Assert.IsType<LocalReferenceExpression>(multiplication.Right).Local);
                var delegateCall = Assert.Single(functionValues);
                Assert.Same(delegateCall, Returned(twice.Body));
                AssertFunctionValueCall(delegateCall, d.Local, integer, 2);
                AssertLiteral(Assert.Single(Assert.Single(selected).Arguments), integer, 3);
                break;
            case "Twice":
                var forward = Assert.IsType<LocalDeclarationStatement>(body.Statements[0]);
                Assert.Same(Assert.Single(declared), body.Statements[1]);
                AssertIntegerProduct(declared[0], integer, 2);
                Assert.Same(Assert.Single(selected), forward.Initializer);
                Assert.Same(forward.Local, Initializer<LocalReferenceExpression>(body, "s").Local);
                AssertLiteral(Assert.Single(selected[0].Arguments), integer, 2);
                break;
            case "n":
                var shadowed = Assert.IsType<LocalDeclarationStatement>(body.Statements[0]);
                AssertLiteral(shadowed.Initializer, integer, 1);
                Assert.Same(shadowed.Local, Initializer<LocalReferenceExpression>(body, "s").Local);
                Assert.Same(Assert.Single(declared[0].Parameters), Assert.IsType<LocalReferenceExpression>(Returned(declared[0].Body)).Local);
                AssertLiteral(Assert.Single(Assert.Single(selected).Arguments), integer, 2);
                break;
        }
    }

    [Theory]
    [InlineData("var seed = 1; int Grow() { return seed + 1; } var r = Grow();", "seed", "Grow", "seed,Grow,r", 1, false, 1)]
    [InlineData("var count = 0; void Bump() { count = count + 1; } Bump(); var r = count;", "count", "Bump", "count,Bump,call,r", 0, true, 1)]
    [InlineData("int x; void Show() { var y = x; } x = 1; Show();", "x", "Show", "x,Show,write,call", null, false, 1, 1)]
    [InlineData("int x; x = 1; Show(); void Show() { var y = x; }", "x", "Show", "x,write,call,Show", null, false, 1, 1)]
    [InlineData("int x; void Set() { x = 1; } Set(); x = 2; var r = x;", "x", "Set", "x,Set,call,write,r", null, true, 1, 2)]
    [InlineData("int x; void Show() { var y = x; } if(flag) { x = 1; } else { x = 2; } Show();", "x", "Show", "x,Show,if,call", null, false, 1, 1, 2)]
    [InlineData("int x; int Peek() { return x; } x = 1; func<int> f = Peek; var r = f();", "x", "Peek", "x,Peek,write,f,r", null, false, 0, 1)]
    [InlineData("int x; void Set() { x = 1; } Set(); var r = x;", "x", "Set", "x,Set,call,r", null, true, 1)]
    [InlineData("int x; void Show() { var y = x; } Show(); Show(); x = 1;", "x", "Show", "x,Show,call,call,write", null, false, 2, 1)]
    public void ALocalFunctionBindsTheSameCapturedStorageAsItsCaller(
        string statements, string variable, string method, string order, int? initial, bool writes, int calls, int? firstWrite = null, int? secondWrite = null)
    {
        var f = new BindingFragments();
        var integer = f.Built.Type("Int32");
        var body = Bind(statements, f);
        var declaration = Assert.IsType<LocalDeclarationStatement>(body.Statements[0]);
        var captured = declaration.Local;
        var function = Assert.Single(body.Statements.OfType<LocalFunctionStatement>());
        var functionNodes = BodyWalker.DescendantsAndSelf(function.Body).ToList();
        var callerNodes = body.Statements.Where(statement => statement != function).SelectMany(BodyWalker.DescendantsAndSelf).ToList();

        Assert.Equal(order.Split(','), body.Statements.Select(statement => statement switch
        {
            LocalDeclarationStatement local => local.Local.Name,
            LocalFunctionStatement localFunction => localFunction.Function.Name,
            ExpressionStatement { Expression: AssignmentExpression } => "write",
            ExpressionStatement { Expression: InvocationExpression } => "call",
            IfStatement => "if",
            _ => statement.GetType().Name,
        }));
        Assert.Equal(variable, captured.Name);
        Assert.Same(integer, captured.Type);
        if(initial is int initialValue)
        {
            AssertLiteral(declaration.Initializer, integer, initialValue);
        }
        else
        {
            Assert.Null(declaration.Initializer);
        }

        Assert.Equal(method, function.Function.Name);
        Assert.Null(function.Function.DeclaringType);
        Assert.Empty(function.Parameters);
        var references = functionNodes.OfType<LocalReferenceExpression>().ToList();
        Assert.NotEmpty(references);
        Assert.All(references, reference => Assert.Same(captured, reference.Local));
        if(writes)
        {
            var write = Assert.Single(functionNodes.OfType<AssignmentExpression>());
            Assert.Same(captured, Assert.IsType<LocalReferenceExpression>(write.Target).Local);
            if(initial is null)
            {
                AssertLiteral(write.Value, integer, 1);
            }
            else
            {
                var add = Assert.IsType<BinaryExpression>(write.Value);
                Assert.Equal(BinaryOperatorKind.Add, add.OperatorKind);
                Assert.Same(captured, Assert.IsType<LocalReferenceExpression>(add.Left).Local);
                AssertLiteral(add.Right, integer, 1);
            }
        }
        else
        {
            Assert.Empty(functionNodes.OfType<AssignmentExpression>());
            switch(method)
            {
                case "Grow":
                    var add = Assert.IsType<BinaryExpression>(Assert.IsType<ReturnStatement>(Assert.Single(function.Body.Statements)).Value);
                    Assert.Equal(BinaryOperatorKind.Add, add.OperatorKind);
                    Assert.Same(captured, Assert.IsType<LocalReferenceExpression>(add.Left).Local);
                    AssertLiteral(add.Right, integer, 1);
                    break;
                case "Peek":
                    var read = Assert.IsType<ReturnStatement>(Assert.Single(function.Body.Statements));
                    Assert.Same(captured, Assert.IsType<LocalReferenceExpression>(read.Value).Local);
                    break;
                default:
                    var local = Assert.IsType<LocalDeclarationStatement>(Assert.Single(function.Body.Statements));
                    Assert.Same(integer, local.Local.Type);
                    Assert.Same(captured, Assert.IsType<LocalReferenceExpression>(local.Initializer).Local);
                    break;
            }
        }

        var callers = callerNodes.OfType<InvocationExpression>().ToList();
        if(calls == 0)
        {
            var reference = Assert.Single(callerNodes.OfType<FunctionReferenceExpression>());
            var invoked = Assert.Single(callers);
            var stored = Assert.Single(body.Statements.OfType<LocalDeclarationStatement>(), local => local.Initializer == reference);
            Assert.Same(function.Function, reference.Method);
            Assert.Null(invoked.Method);
            Assert.Same(stored.Local, Assert.IsType<LocalReferenceExpression>(invoked.Receiver).Local);
        }
        else
        {
            Assert.Equal(calls, callers.Count);
            Assert.All(callers, call => Assert.Same(function.Function, call.Method));
        }

        var written = callerNodes.OfType<AssignmentExpression>().ToList();
        Assert.Equal(secondWrite is not null ? 2 : firstWrite is not null ? 1 : 0, written.Count);
        if(firstWrite is int first)
        {
            Assert.Same(captured, Assert.IsType<LocalReferenceExpression>(written[0].Target).Local);
            AssertLiteral(written[0].Value, integer, first);
        }

        if(secondWrite is int second)
        {
            Assert.Same(captured, Assert.IsType<LocalReferenceExpression>(written[1].Target).Local);
            AssertLiteral(written[1].Value, integer, second);
        }

        if(secondWrite.HasValue)
        {
            var branch = Assert.Single(body.Statements.OfType<IfStatement>());
            Assert.Equal("flag", Assert.IsType<LocalReferenceExpression>(branch.Condition).Local.Name);
            Assert.Same(written[0], Assert.IsType<ExpressionStatement>(Assert.Single(branch.ThenBranch.Statements)).Expression);
            Assert.Same(written[1], Assert.IsType<ExpressionStatement>(Assert.Single(Assert.IsType<Block>(branch.ElseBranch).Statements)).Expression);
        }

        if(method is "Set" or "Bump")
        {
            Assert.Same(captured, Initializer<LocalReferenceExpression>(body, "r").Local);
        }
    }

    [Fact]
    public void ALocalFunctionReadsItsEnclosingReceiver()
    {
        var fragments = new BindingFragments();
        var declaration = ParsedSyntax.Parse("""
            public class Counter
            {
                public int count = 1;

                public int Read()
                {
                    int Peek()
                    {
                        return count + this.count;
                    }

                    return Peek();
                }
            }
            """, MistParser.WithPositions.ParseTypeDeclaration);
        var counter = new ClassType("Counter", "Probe", fragments.Types, null, declaration);
        fragments.Register(counter);
        new ConcreteTypeBuilder(fragments.Builder, fragments.Builder.Resolver).Build(counter);
        MemberBinder.BindAll([counter], fragments.Builder);

        var integer = fragments.Built.Type("Int32");
        var count = Assert.Single(counter.FieldsList);
        AssertLiteral(count.Initializer, integer, 1);
        var read = Assert.Single(counter.MethodsList);
        var body = read.Body!;
        var peek = Assert.Single(body.Statements.OfType<LocalFunctionStatement>());
        var returned = Assert.IsType<ReturnStatement>(Assert.Single(peek.Body.Statements));
        var value = Assert.IsType<BinaryExpression>(returned.Value);
        Assert.Equal(BinaryOperatorKind.Add, value.OperatorKind);
        Assert.Same(integer, value.Type);
        Assert.Same(count, Assert.IsType<FieldReferenceExpression>(value.Left).Field);
        var member = Assert.IsType<MemberAccessExpression>(value.Right);
        Assert.Same(count, Assert.IsType<FieldResult>(member.Member).Field);
        Assert.Same(counter, Assert.IsType<ThisExpression>(member.Receiver).Type);
        var nested = Assert.IsType<InvocationExpression>(Assert.IsType<ReturnStatement>(body.Statements[1]).Value);
        Assert.Same(peek.Function, nested.Method);

        var caller = Bind("var r = new Counter().Read();", fragments);
        var call = Initializer<InvocationExpression>(caller, "r");
        Assert.Same(read, call.Method);
        Assert.Same(counter, Assert.IsType<NewExpression>(Assert.IsType<MemberAccessExpression>(call.Receiver).Receiver).Type);
    }

    [Theory]
    [InlineData("with var w = 1; int Twice(int x) { return x * w; } var r = Twice(2);")]
    [InlineData("var before = 0; with var w = 1; int Twice(int x) { return x * w; } var r = Twice(2);")]
    public void AFunctionAfterAWithDeclarationBelongsToItsTail(string statements)
    {
        var f = new BindingFragments();
        var integer = f.Built.Type("Int32");
        var body = Bind(statements, f);
        var tail = Assert.IsType<WithBlockStatement>(body.Statements.Last());

        Assert.DoesNotContain(body.Statements, statement => statement is LocalFunctionStatement);
        var twice = Assert.Single(tail.Body.Statements.OfType<LocalFunctionStatement>());
        var binding = tail.Binding;
        Assert.NotNull(binding);
        Assert.Same(integer, binding.Type);
        AssertLiteral(tail.Value, integer, 1);
        Assert.Same(twice, tail.Body.Statements[0]);
        var returned = Assert.IsType<ReturnStatement>(Assert.Single(twice.Body.Statements));
        var product = Assert.IsType<BinaryExpression>(returned.Value);
        Assert.Equal(BinaryOperatorKind.Multiply, product.OperatorKind);
        Assert.Same(Assert.Single(twice.Parameters), Assert.IsType<LocalReferenceExpression>(product.Left).Local);
        Assert.Same(binding, Assert.IsType<LocalReferenceExpression>(product.Right).Local);
        var call = Initializer<InvocationExpression>(tail.Body, "r");
        Assert.Same(twice.Function, call.Method);
        AssertLiteral(Assert.Single(call.Arguments), integer, 2);
    }

    private static void AssertLiteral(Expression? expression, ClassType type, object expected)
    {
        var literal = Assert.IsType<LiteralExpression>(expression);
        Assert.Same(type, literal.Type);
        Assert.Equal(expected, literal.Value);
    }

    private static void AssertIntegerProduct(LocalFunctionStatement function, ClassType integer, int factor)
    {
        var parameter = Assert.Single(function.Parameters);
        Assert.Same(Assert.Single(function.Function.ParametersList), parameter.Parameter);
        var product = Assert.IsType<BinaryExpression>(Returned(function.Body));
        Assert.Equal(BinaryOperatorKind.Multiply, product.OperatorKind);
        Assert.Same(integer, product.Type);
        Assert.Same(parameter, Assert.IsType<LocalReferenceExpression>(product.Left).Local);
        AssertLiteral(product.Right, integer, factor);
    }

    private static void AssertRecursiveBranch(
        LocalFunctionStatement function, ClassType integer, BinaryOperatorKind kind, int bound, ClassType result, object value)
    {
        var branch = Assert.IsType<IfStatement>(function.Body.Statements[0]);
        var comparison = Assert.IsType<BinaryExpression>(branch.Condition);
        Assert.Equal(kind, comparison.OperatorKind);
        Assert.Same(Assert.Single(function.Parameters), Assert.IsType<LocalReferenceExpression>(comparison.Left).Local);
        AssertLiteral(comparison.Right, integer, bound);
        AssertLiteral(Returned(branch.ThenBranch), result, value);
    }

    private static void AssertReducedArgument(LocalFunctionStatement caller, InvocationExpression call, ClassType integer)
    {
        var argument = Assert.IsType<BinaryExpression>(Assert.Single(call.Arguments));
        Assert.Equal(BinaryOperatorKind.Subtract, argument.OperatorKind);
        Assert.Same(integer, argument.Type);
        Assert.Same(Assert.Single(caller.Parameters), Assert.IsType<LocalReferenceExpression>(argument.Left).Local);
        AssertLiteral(argument.Right, integer, 1);
    }

    private static Expression? Returned(Block body)
    {
        return Assert.IsType<ReturnStatement>(body.Statements.Last()).Value;
    }

    private static void AssertFunctionValueCall(InvocationExpression call, LocalVariable storage, ClassType integer, int value)
    {
        var callable = Assert.IsAssignableFrom<IFunctionType>(storage.Type);
        Assert.Same(integer, Assert.Single(callable.ParameterTypes));
        Assert.Same(integer, callable.ReturnType);
        Assert.Same(storage, Assert.IsType<LocalReferenceExpression>(call.Receiver).Local);
        Assert.Same(integer, call.Type);
        AssertLiteral(Assert.Single(call.Arguments), integer, value);
    }

    private static T Initializer<T>(Block body, string name) where T : Expression
    {
        return Assert.IsType<T>(body.Statements.OfType<LocalDeclarationStatement>().Single(local => local.Local.Name == name).Initializer);
    }

    private static Block Bind(string statements, BindingFragments? f = null)
    {
        f ??= new BindingFragments();
        var task = f.Built.Type("Task<>");
        if(task.TypeParametersList.Count == 0)
        {
            var result = new TypeParameter("T", 0, task.Scope, task);
            task.TypeParametersList.Add(result);
            task.MethodsList.Add(new Method("Drop", result, [], DeclarationFragments.Public with { IsIntrinsic = true })
            {
                DeclaringType = task,
                Scope = task.Scope,
            });
            f.Register(task);
        }

        var enclosing = new BindingContext(f.Scope, f.Built.Type("Void"));
        var preamble = ParsedSyntax.Block("{ var flag = true; }");
        var locals = BodyBinder.BindStatementList(preamble, preamble.Statements, f.Scope, enclosing, f.Builder);
        var flag = Assert.IsType<LocalDeclarationStatement>(Assert.Single(locals.Statements));
        var literal = Assert.IsType<LiteralExpression>(flag.Initializer);
        Assert.Same(f.Built.Type("Boolean"), flag.Local.Type);
        Assert.Same(flag.Local.Type, literal.Type);
        Assert.True(Assert.IsType<bool>(literal.Value));

        var syntax = ParsedSyntax.Block("{ " + statements + " }");
        var body = BodyBinder.BindStatementList(syntax, syntax.Statements, f.Scope, enclosing, f.Builder);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
        return body;
    }
}