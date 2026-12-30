using Mist.ProgramAnalysis;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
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
    }

    [Theory]
    [InlineData("var r = Twice(2); int Twice(int x) { return x * 2; } var s = r;")]
    [InlineData("int Fact(int n) { if(n <= 1) { return 1; } return n * Fact(n - 1); } var r = Fact(3);")]
    [InlineData("bool IsEven(int n) { if(n == 0) { return true; } return IsOdd(n - 1); } bool IsOdd(int n) { if(n == 0) { return false; } return IsEven(n - 1); } var r = IsEven(2);")]
    [InlineData("var seed = 1; int Grow() { return seed + 1; } var r = Grow();")]
    [InlineData("var count = 0; void Bump() { count = count + 1; } Bump(); var r = count;")]
    [InlineData("public static int Sq(int x) { return x * x; } var r = Sq(2);")]
    [InlineData("private int Sq(int x) { return x * x; } var r = Sq(2);")]
    [InlineData("static int Sq(int x) { return x * x; } var r = Sq(2);")]
    [InlineData("int x; void Show() { var y = x; } x = 1; Show();")]
    [InlineData("int x; x = 1; Show(); void Show() { var y = x; }")]
    [InlineData("int x; void Set() { x = 1; } Set(); x = 2; var r = x;")]
    [InlineData("int x; void Show() { var y = x; } if(flag) { x = 1; } else { x = 2; } Show();")]
    [InlineData("int x; int Peek() { return x; } x = 1; func<int> f = Peek; var r = f();")]
    [InlineData("int Outer(int x) { int Inner(int y) { return y + x; } return Inner(1); } var r = Outer(1);")]
    [InlineData("func<int, int> g = v => { int L(int w) { return w * 3; } return L(v); }; var r = g(1);")]
    [InlineData("int Twice(int x) { func<int, int> d = y => y * x; return d(2); } var r = Twice(3);")]
    [InlineData("var n = 1; { int n(int q) { return q; } var r = n(2); } var s = n;")]
    [InlineData("with var w = 1; int Twice(int x) { return x * w; } var r = Twice(2);")]
    public void AShapeTheSpecAdmits_BindsItsLocalFunctions(string statements)
    {
        var body = Bind(statements);
        var nodes = BodyWalker.DescendantsAndSelf(body).ToList();
        Assert.DoesNotContain(nodes, node => node is ErrorExpression or UnresolvedExpression);
        var declared = nodes.OfType<LocalFunctionStatement>().Select(function => function.Function).ToList();
        var referenced = nodes.OfType<MethodReferenceExpression>().Select(reference => reference.Method)
            .Concat(nodes.OfType<FunctionReferenceExpression>().Select(reference => reference.Method));
        Assert.All(declared, function => Assert.Contains(function, referenced));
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
    }

    [Fact]
    public void AFunctionAfterAWithDeclarationBelongsToItsTail()
    {
        var body = Bind("var before = 0; with var w = 1; int Twice(int x) { return x * w; } var r = Twice(2);");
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
        _ = f.Local("flag", f.Built.Type("Boolean"));
        var task = f.Built.Type("Task<>");
        var result = new TypeParameter("T", 0, task.Scope, task);
        task.TypeParametersList.Add(result);
        task.MethodsList.Add(new Method("Drop", result, [], DeclarationFragments.Public with { IsIntrinsic = true })
        {
            DeclaringType = task,
            Scope = task.Scope,
        });
        f.Register(task);
        var syntax = ParsedSyntax.Block("{ " + statements + " }");
        var scope = owner is null ? f.Scope : new BodyScope(new MethodScope(owner.Scope));
        var enclosing = new BindingContext(scope, owner is null ? f.Built.Type("Void") : f.Built.Type("Int32"));
        var body = BodyBinder.BindStatementList(syntax, syntax.Statements, scope, enclosing, f.Builder);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
        return body;
    }
}