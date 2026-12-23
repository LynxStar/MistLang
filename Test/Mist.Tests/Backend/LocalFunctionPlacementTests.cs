using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.Backend;

public sealed class LocalFunctionPlacementTests
{
    private readonly LifetimeFragments f = new();

    [Fact]
    [Trait("Tier", "1")]
    public void AFunctionThatCallsALaterOneIsWrittenBesideIt()
    {
        var later = Function("Later");
        var first = Function("First", Calling(later));
        var captured = Declare(f.Local("captured"), f.New(1));

        Assert.Equal([captured, first, later], LocalFunctionPlacement.Ordered([first, captured, later]));
        Assert.Equal([first, captured], LocalFunctionPlacement.Ordered([first, captured]));
        Assert.Equal([later, captured, first], LocalFunctionPlacement.Ordered([later, captured, first]));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void OnlyTheLaterFunctionsTheStatementsReachAreNeeded()
    {
        var inner = Function("Inner");
        var outer = Function("Outer", Calling(inner));
        var unused = Function("Unused");
        var call = Calling(outer);

        Assert.Equal([outer, inner], LocalFunctionPlacement.NeededThrough([call, unused, outer, inner], last: 0));
        Assert.Empty(LocalFunctionPlacement.NeededThrough([outer, inner, call], last: 2));
        Assert.Empty(LocalFunctionPlacement.NeededThrough([Declare(f.Local("held"), f.New(1)), unused], last: 0));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AFunctionTheReleasedLocalsInitializerCallsIsWrittenAheadOfTheTry()
    {
        var make = Function("Make", Return(f.New(1)), f.Token);
        var held = f.Local("held");
        var body = HandBuiltModel.Block(Declare(held, Called(make)), Run(f.Call(f.Peek, Ref(held))), make);

        var emitted = Emitted(body);

        Assert.Matches(@"^Token held = Make\(\);\s*Token Make\(\)\s*\{[^}]*\}\s*try", emitted);
        Assert.Equal(1, emitted.Split("Token Make()", StringSplitOptions.None).Length - 1);
    }

    private LocalFunctionStatement Function(string name, Statement? statement = null, IMistType? returns = null)
    {
        var function = new Method(name, returns ?? f.Void, [], default) { Body = statement is null ? HandBuiltModel.Block() : HandBuiltModel.Block(statement) };
        return new LocalFunctionStatement(function, []);
    }

    private static ExpressionStatement Calling(LocalFunctionStatement called)
    {
        return Run(Called(called));
    }

    private static InvocationExpression Called(LocalFunctionStatement called)
    {
        var node = HandBuiltModel.Node();
        return new InvocationExpression(node, new MethodReferenceExpression(node, called.Function), [], called.Function.ReturnType, called.Function, []);
    }
}