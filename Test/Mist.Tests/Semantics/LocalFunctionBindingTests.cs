using Mist.ProgramAnalysis;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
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
        var body = Bind("int Twice(int x) { return x * 2; } var r = Twice(2);");
        var function = Assert.Single(body.Statements.OfType<LocalFunctionStatement>());
        var call = Initializer<InvocationExpression>(body, "r");

        Assert.Equal("Twice", function.Function.Name);
        Assert.Null(function.Function.DeclaringType);
        _ = Assert.Single(function.Parameters);
        Assert.Same(function.Function, Assert.IsType<MethodReferenceExpression>(call.Receiver).Method);
        Assert.Same(function.Function, call.Method);
        Assert.Same(function.Function.ParametersList[0].Type, Assert.Single(call.ParameterTypes!));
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
        var body = Bind("int Twice(int x) { return x * 2; } func<int, int> f = Twice;");
        var reference = Initializer<FunctionReferenceExpression>(body, "f");

        Assert.Same(Assert.Single(body.Statements.OfType<LocalFunctionStatement>()).Function, reference.Method);
        Assert.Null(reference.Receiver);
    }

    [Fact]
    public void AParameterWhereIsTheParametersType()
    {
        var body = Bind("int Half(int x) where x > 0 { return x / 2; } var h = Half(8);");
        var function = Assert.Single(body.Statements.OfType<LocalFunctionStatement>());
        var type = Assert.IsType<RefinedType>(Assert.Single(function.Function.ParametersList).Type);

        Assert.Same(type, Assert.Single(function.Parameters).Type);
        Assert.Same(type, Assert.Single(Initializer<InvocationExpression>(body, "h").ParameterTypes!));
        var comparison = Assert.IsType<ComparisonPattern>(type.Predicate);
        var bound = Assert.IsType<LiteralExpression>(comparison.Bound);
        Assert.Equal(ComparisonKind.GreaterThan, comparison.Kind);
        Assert.Equal(0, bound.Value);
        Assert.Same(type.BaseType, bound.Type);
    }

    [Theory]
    [InlineData("var r = Twice(2); int Twice(int x) { return x * 2; } var s = r;", "Twice", "Twice")]
    [InlineData("int Fact(int n) { if(n <= 1) { return 1; } return n * Fact(n - 1); } var r = Fact(3);", "Fact", "Fact,Fact")]
    [InlineData("bool IsEven(int n) { if(n == 0) { return true; } return IsOdd(n - 1); } bool IsOdd(int n) { if(n == 0) { return false; } return IsEven(n - 1); } var r = IsEven(2);", "IsEven,IsOdd", "IsOdd,IsEven,IsEven")]
    [InlineData("public static int Sq(int x) { return x * x; } var r = Sq(2);", "Sq", "Sq")]
    [InlineData("private int Sq(int x) { return x * x; } var r = Sq(2);", "Sq", "Sq")]
    [InlineData("static int Sq(int x) { return x * x; } var r = Sq(2);", "Sq", "Sq")]
    [InlineData("int Outer(int x) { int Inner(int y) { return y + x; } return Inner(1); } var r = Outer(1);", "Outer,Inner", "Inner,Outer")]
    [InlineData("func<int, int> g = v => { int L(int w) { return w * 3; } return L(v); }; var r = g(1);", "L", "L")]
    [InlineData("int Twice(int x) { func<int, int> d = y => y * x; return d(2); } var r = Twice(3);", "Twice", "Twice")]
    [InlineData("var n = 1; { int n(int q) { return q; } var r = n(2); } var s = n;", "n", "n")]
    public void AShapeTheSpecAdmits_BindsItsLocalFunctions(string statements, string functions, string calls)
    {
        var f = new BindingFragments();
        var body = Bind(statements, f);
        var nodes = BodyWalker.DescendantsAndSelf(body).ToList();
        var declared = nodes.OfType<LocalFunctionStatement>().ToList();
        var selected = nodes.OfType<InvocationExpression>().Where(call => call.Method is not null).ToList();

        Assert.DoesNotContain(nodes, node => node is ErrorExpression or UnresolvedExpression);
        Assert.Equal(functions.Split(','), declared.Select(function => function.Function.Name));
        Assert.Equal(calls.Split(','), selected.Select(call => call.Method!.Name));
        foreach(var call in selected)
        {
            var function = Assert.Single(declared, statement => statement.Function == call.Method);
            var parameter = Assert.Single(function.Parameters);
            Assert.Same(f.Built.Type("Int32"), parameter.Type);
            Assert.Same(parameter.Type, Assert.Single(call.ParameterTypes!));
            Assert.Same(function.Function.ReturnType, call.Type);
            Assert.Same(function.Function, Assert.IsType<MethodReferenceExpression>(call.Receiver).Method);
        }

        if(functions == "n")
        {
            var outer = Assert.IsType<LocalDeclarationStatement>(body.Statements[0]);
            Assert.Same(outer.Local, Initializer<LocalReferenceExpression>(body, "s").Local);
        }
    }

    [Theory]
    [InlineData("var seed = 1; int Grow() { return seed + 1; } var r = Grow();", "seed", "Grow", 1, false, 1)]
    [InlineData("var count = 0; void Bump() { count = count + 1; } Bump(); var r = count;", "count", "Bump", 0, true, 1)]
    [InlineData("int x; void Show() { var y = x; } x = 1; Show();", "x", "Show", null, false, 1, 1)]
    [InlineData("int x; x = 1; Show(); void Show() { var y = x; }", "x", "Show", null, false, 1, 1)]
    [InlineData("int x; void Set() { x = 1; } Set(); x = 2; var r = x;", "x", "Set", null, true, 1, 2)]
    [InlineData("int x; void Show() { var y = x; } if(flag) { x = 1; } else { x = 2; } Show();", "x", "Show", null, false, 1, 1, 2)]
    [InlineData("int x; int Peek() { return x; } x = 1; func<int> f = Peek; var r = f();", "x", "Peek", null, false, 0, 1)]
    [InlineData("int x; void Set() { x = 1; } Set(); var r = x;", "x", "Set", null, true, 1)]
    [InlineData("int x; void Show() { var y = x; } Show(); Show(); x = 1;", "x", "Show", null, false, 2, 1)]
    public void ALocalFunctionBindsTheSameCapturedStorageAsItsCaller(
        string statements, string variable, string method, int? initial, bool writes, int calls, int? firstWrite = null, int? secondWrite = null)
    {
        var f = new BindingFragments();
        var integer = f.Built.Type("Int32");
        var body = Bind(statements, f);
        var declaration = Assert.IsType<LocalDeclarationStatement>(body.Statements[0]);
        var captured = declaration.Local;
        var function = Assert.Single(body.Statements.OfType<LocalFunctionStatement>());
        var functionNodes = BodyWalker.DescendantsAndSelf(function.Body).ToList();
        var callerNodes = body.Statements.Where(statement => statement != function).SelectMany(BodyWalker.DescendantsAndSelf).ToList();

        Assert.Equal(variable, captured.Name);
        Assert.Same(integer, captured.Type);
        if(initial is int initialValue)
        {
            assertLiteral(declaration.Initializer, initialValue);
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
                assertLiteral(write.Value, 1);
            }
            else
            {
                var add = Assert.IsType<BinaryExpression>(write.Value);
                Assert.Equal(BinaryOperatorKind.Add, add.OperatorKind);
                Assert.Same(captured, Assert.IsType<LocalReferenceExpression>(add.Left).Local);
                assertLiteral(add.Right, 1);
            }
        }
        else
        {
            Assert.Empty(functionNodes.OfType<AssignmentExpression>());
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
            assertLiteral(written[0].Value, first);
        }

        if(secondWrite is int second)
        {
            Assert.Same(captured, Assert.IsType<LocalReferenceExpression>(written[1].Target).Local);
            assertLiteral(written[1].Value, second);
        }

        void assertLiteral(Expression? expression, int expected)
        {
            var literal = Assert.IsType<LiteralExpression>(expression);
            Assert.Same(integer, literal.Type);
            Assert.Equal(expected, literal.Value);
        }
    }

    [Fact]
    public void ALocalFunctionReadsItsEnclosingReceiver()
    {
        var fragments = new BindingFragments();
        var counter = HandBuiltModel.Class("Counter");
        var count = new Field("count", fragments.Built.Type("Int32"), default, DeclarationFragments.Public) { DeclaringType = counter };
        counter.FieldsList.Add(count);
        fragments.Register(counter);
        var body = Bind("int Peek() { return count + this.count; } return Peek();", fragments, counter);

        var peek = Assert.Single(body.Statements.OfType<LocalFunctionStatement>());
        var value = Assert.IsType<BinaryExpression>(Assert.IsType<ReturnStatement>(Assert.Single(peek.Body.Statements)).Value);
        Assert.Same(count, Assert.IsType<FieldReferenceExpression>(value.Left).Field);
        var member = Assert.IsType<MemberAccessExpression>(value.Right);
        Assert.Same(count, Assert.IsType<FieldResult>(member.Member).Field);
        Assert.Same(counter, Assert.IsType<ThisExpression>(member.Receiver).Type);

        var read = new Method("Read", fragments.Built.Type("Int32"), [], DeclarationFragments.Public)
        {
            DeclaringType = counter,
            Body = body,
        };
        counter.MethodsList.Add(read);
        counter.ConstructorsList.Add(new Constructor("Counter", counter, [], DeclarationFragments.Public) { DeclaringType = counter });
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
        var body = Bind(statements);
        var tail = Assert.IsType<WithBlockStatement>(body.Statements.Last());

        Assert.DoesNotContain(body.Statements, statement => statement is LocalFunctionStatement);
        var twice = Assert.Single(tail.Body.Statements.OfType<LocalFunctionStatement>());
        Assert.Same(twice.Function, Initializer<InvocationExpression>(tail.Body, "r").Method);
        Assert.Contains(BodyWalker.DescendantsAndSelf(twice.Body), node => node is LocalReferenceExpression reference
            && ReferenceEquals(reference.Local, tail.Binding));
    }

    private static T Initializer<T>(Block body, string name) where T : Expression
    {
        return Assert.IsType<T>(body.Statements.OfType<LocalDeclarationStatement>().Single(local => local.Local.Name == name).Initializer);
    }

    private static Block Bind(string statements, BindingFragments? f = null, ClassType? owner = null)
    {
        f ??= new BindingFragments();
        var task = f.Built.Type("Task<>");
        if(task.TypeParametersList.Count == 0)
        {
            _ = f.Local("flag", f.Built.Type("Boolean"));
            var result = new TypeParameter("T", 0, task.Scope, task);
            task.TypeParametersList.Add(result);
            task.MethodsList.Add(new Method("Drop", result, [], DeclarationFragments.Public with { IsIntrinsic = true })
            {
                DeclaringType = task,
                Scope = task.Scope,
            });
            f.Register(task);
        }

        var syntax = ParsedSyntax.Block("{ " + statements + " }");
        var scope = owner is null ? f.Scope : new BodyScope(new MethodScope(owner.Scope));
        var enclosing = new BindingContext(scope, owner is null ? f.Built.Type("Void") : f.Built.Type("Int32"));
        var body = BodyBinder.BindStatementList(syntax, syntax.Statements, scope, enclosing, f.Builder);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
        return body;
    }
}