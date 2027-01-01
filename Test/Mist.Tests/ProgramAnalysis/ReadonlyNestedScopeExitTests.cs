using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// A Drop the compiler inserts at the end of a function nested in a readonly member is a call that member's
/// context makes, as a written one is (readonly-contexts Requirement 11.7).
/// </summary>
[Trait("Tier", "2")]
public sealed class ReadonlyNestedScopeExitTests
{
    private const string Refused = "MIST0257@38: Cannot call 'Drop' from readonly method 'Peek': it is not readonly. A non-readonly call requires a local member on an owned receiver.";

    private readonly LifetimeFragments f = new();

    [Theory]
    [InlineData("lambda-result")]
    [InlineData("lambda-body")]
    [InlineData("lambda-in-lambda")]
    [InlineData("local-function")]
    [InlineData("async-block")]
    public void ANestedScopesExitDropIsRefusedOnceInAReadonlyMember(string scope)
    {
        Assert.Equal([Refused], Reported(Peek(Nested(scope), isReadonly: true)));
        Assert.Empty(Reported(Peek(Nested(scope), isReadonly: false)));
    }

    [Theory]
    [InlineData("lambda-result")]
    [InlineData("local-function")]
    [InlineData("async-block")]
    public void ANestedScopeMayEndAValueWhoseDropIsReadonlyOrLocal(string scope)
    {
        foreach(var promise in new[] { new MemberModifiers { IsReadonly = true }, new MemberModifiers { IsLocal = true } })
        {
            var drop = f.Token.MethodsList.Single(method => method.Name == "Drop");
            _ = f.Token.MethodsList.Remove(drop);
            f.Token.MethodsList.Add(new Method("Drop", f.Void, [], promise) { DeclaringType = f.Token });

            Assert.Empty(Reported(Peek(Nested(scope), isReadonly: true)));
        }
    }

    [Fact]
    public void ALambdaThatIsAReadonlyGettersWholeBodyIsJudgedOnce()
    {
        var lambda = Discarding();
        var property = new Property("Later", lambda.Type, new MemberModifiers { IsReadonly = true })
        {
            Getter = new PropertyAccessor { ExpressionBody = lambda },
            DeclaringType = f.Box,
        };

        var finding = Assert.Single(f.Model.Analyze(new ReadonlyAnalyzer(), lambda, owner: f.Box, member: property));

        Assert.Equal("MIST0257", finding.Number.Value);
    }

    [Theory]
    [InlineData("async-block", false)]
    [InlineData("lambda-result", true)]
    [InlineData("lambda-body", true)]
    [InlineData("local-function", true)]
    [InlineData("async-in-lambda", true)]
    [InlineData("async-in-local-function", true)]
    [InlineData("async-in-async", false)]
    public void InferenceCountsTheExitsOfANestedScopeThatRunsAndNotOfAFunctionNothingCalls(string scope, bool expectedReadonly)
    {
        Assert.Equal(expectedReadonly, new ReadonlyInference(new FlowGraphs()).IsReadonly(Peek(Nested(scope), isReadonly: false)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AMemberThatCallsALambdaDiscardingALinearResultIsNotInferredReadonly(bool inAsyncBlock)
    {
        var lambda = inAsyncBlock ? f.Lambda(HandBuiltModel.Block(Nested("async-block"))) : Discarding();
        var held = new LocalVariable("held", lambda.Type);
        var call = new InvocationExpression(HandBuiltModel.Node(), Ref(held), [], f.Void, method: null, []);

        Assert.False(new ReadonlyInference(new FlowGraphs()).IsReadonly(Peek(HandBuiltModel.Block(Declare(held, lambda), Run(call)), isReadonly: false)));
    }

    [Fact]
    public void AMemberThatCallsALocalFunctionWhoseAsyncBlockDiscardsALinearResultIsNotInferredReadonly()
    {
        var inner = f.Function("inner", HandBuiltModel.Block(Nested("async-block")));

        Assert.False(new ReadonlyInference(new FlowGraphs()).IsReadonly(Peek(HandBuiltModel.Block(new LocalFunctionStatement(inner, []), Run(f.Call(inner))), isReadonly: false)));
    }

    [Fact]
    public void ALambdaThatDiscardsALinearResultIsNotInferredReadonly()
    {
        Assert.False(new ReadonlyInference(new FlowGraphs()).IsReadonly(Discarding()));
    }

    private Statement Nested(string scope)
    {
        var body = HandBuiltModel.Block(Run(Made()));
        return scope switch
        {
            "lambda-result" => Run(Discarding()),
            "lambda-body" => Run(f.Lambda(body)),
            "lambda-in-lambda" => Run(f.Lambda(HandBuiltModel.Block(Run(Discarding())))),
            "local-function" => new LocalFunctionStatement(f.Function("inner", body), []),
            "async-in-lambda" => Run(f.Lambda(HandBuiltModel.Block(Nested("async-block")))),
            "async-in-local-function" => new LocalFunctionStatement(f.Function("inner", HandBuiltModel.Block(Nested("async-block"))), []),
            "async-in-async" => Async(HandBuiltModel.Block(Nested("async-block"))),
            _ => Async(body),
        };
    }

    private LocalDeclarationStatement Async(Block body)
    {
        return Declare(f.Local("pending", f.ValueTaskOf(f.Int32)), new AsyncBlockExpression(HandBuiltModel.Node(), body, f.ValueTaskOf(f.Int32), isValueTask: true));
    }

    private LambdaExpression Discarding()
    {
        return new LambdaExpression(HandBuiltModel.Node(), [], Made(), null, false, f.Model.Interner.GetOrCreateFunctionType([], f.Void));
    }

    private InvocationExpression Made()
    {
        var made = f.Call(f.Make);
        return new InvocationExpression(HandBuiltModel.Node(37), made.Receiver, [], f.Token, new Method("Make", f.Token, [], new MemberModifiers { IsStatic = true, IsReadonly = true }) { DeclaringType = f.Sink }, []);
    }

    private Method Peek(Statement nested, bool isReadonly)
    {
        return new Method("Peek", f.Void, [], new MemberModifiers { IsReadonly = isReadonly }) { Body = HandBuiltModel.Block(nested), DeclaringType = f.Box };
    }

    private List<string> Reported(Method method)
    {
        return [.. f.Model.Analyze(new ReadonlyAnalyzer(), method.Body, owner: method.DeclaringType, member: method)
            .Select(finding => $"{finding.Number.Value}@{finding.Position().Start.Column}: {finding.Message}")];
    }
}