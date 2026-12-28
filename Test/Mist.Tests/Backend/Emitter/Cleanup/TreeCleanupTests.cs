using Mist.Backends.CSharpTranspiler.Emitter.Cleanup;
using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.Backends.CSharpTranspiler.Emitter.Storage;
using Mist.ProgramModel.Model.Enums;

namespace Mist.Tests.Backend.Emitter.Cleanup;

[Trait("Tier", "1")]
public sealed class TreeCleanupTests
{
    private readonly CsNamed integer = new("System", "Int32");

    private static CsMethod Method(params CsStatement[] steps)
    {
        var signature = new CsSignature(new CsNamed("Example", "Point"), "Point", null, false, []);
        return new CsMethod(Accessibility.Public, signature, [], null, new CsBlock([.. steps]));
    }

    [Fact]
    public void AnAdjacentSingleUseCallFoldsIntoItsReturn()
    {
        var local = new CsLocal("t", integer, true);
        var call = new CsCall(new CsMember(new CsThis(), "Read"), []);
        var declare = new CsDeclarationStatement(local, call);
        var use = new CsReturn(new CsVariable(local));

        var folded = TreeCleanup.Clean(Method(declare, use));
        Assert.Equal(new CsReturn(call), Assert.Single(folded.Body.Statements));
    }

    [Fact]
    public void ADelegationInsideAGuardedRegionIsRefusedByName()
    {
        var signature = new CsSignature(new CsNamed("Example", "Point"), "Point", null, false, [integer]);
        var chain = new CsDelegation(signature, [new CsLiteral(0, integer)]);
        var end = new CsEvaluate(new CsCall(new CsMember(new CsThis(), "End"), []));

        var refusal = Assert.Throws<UnsupportedConstructException>(() => TreeCleanup.Clean(Method(new CsTry(new CsBlock([chain]), new CsBlock([end])))));

        Assert.Equal("constructor delegation after other steps or inside a guarded region", refusal.Message);
        Assert.Same(chain, TreeCleanup.Clean(Method(chain, end)).Initializer);
    }

    [Fact]
    public void ParameterReadsDirectlyBeforeADelegationAreNamedInIt()
    {
        var signature = new CsSignature(new CsNamed("Example", "Point"), "Point", null, false, [integer, integer]);
        var only = new CsLocal("only", integer, false);
        var first = new CsLocal("t", integer, true);
        var second = new CsLocal("t", integer, true);
        var zero = new CsLiteral(0, integer);
        var chain = new CsDelegation(signature, [new CsVariable(first), zero]);
        var method = Method(new CsDeclarationStatement(first, new CsVariable(only)), chain) with { Parameters = [only] };

        var cleaned = TreeCleanup.Clean(method);

        Assert.Equal([new CsVariable(only), zero], cleaned.Initializer!.Arguments.AsEnumerable());
        Assert.Empty(cleaned.Body.Statements);

        var computed = new CsDeclarationStatement(second, new CsCall(new CsMember(new CsTypeName(new CsNamed("Example", "Point")), "Make"), []));
        var late = Method(computed, new CsDelegation(signature, [new CsVariable(second), zero])) with { Parameters = [only] };
        var prepared = TreeCleanup.Clean(late);
        Assert.True(prepared.Initializer!.Arguments is [CsCall { Target: CsNew { Arguments: [CsLambda { Body.Statements: [CsDeclarationStatement, CsReturn] }] } }, CsLiteral]);
        Assert.Empty(prepared.Body.Statements);
    }

    [Fact]
    public void ALocalReadInCleanupStartsFromTheDefaultOfItsStorage()
    {
        var held = new CsLocal("held", integer, false);
        var other = new CsLocal("other", integer, false);
        var owns = new CsLocal("owns", new CsNamed("System", "Boolean"), true);
        var fill = new CsAssign(new CsVariable(held), new CsCall(new CsMember(new CsThis(), "Make"), []));
        var end = new CsIf(new CsVariable(owns), new CsBlock([new CsEvaluate(new CsCall(new CsMember(new CsVariable(held), "Drop"), []))]), null);
        var input = Method(new CsDeclarationStatement(held, null), new CsDeclarationStatement(other, null),
            new CsDeclarationStatement(owns, new CsLiteral(false, owns.Type)), new CsTry(new CsBlock([fill]), new CsBlock([end])));

        var cleaned = TreeCleanup.Clean(input).Body.Statements;

        Assert.Equal(new CsDeclarationStatement(held, new CsDefault(integer)), cleaned[0]);
        Assert.Equal(new CsDeclarationStatement(other, null), cleaned[1]);
    }

    [Fact]
    public void AnInterveningCallPreventsFolding()
    {
        var local = new CsLocal("t", integer, true);
        var read = new CsMember(new CsThis(), "x");
        var write = new CsEvaluate(new CsCall(new CsMember(new CsThis(), "Mutate"), []));
        var input = Method(new CsDeclarationStatement(local, read), write, new CsReturn(new CsVariable(local)));

        Assert.Equal(input.Body.Statements.ToArray(), TreeCleanup.Clean(input).Body.Statements.ToArray());
    }

    [Fact]
    public void AnotherUseInsideABranchKeepsTheDeclaration()
    {
        var local = new CsLocal("t", new CsNamed("System", "Boolean"), true);
        var read = new CsVariable(local);
        var test = new CsIf(read, new CsBlock([new CsReturn(read)]), null);
        var input = Method(new CsDeclarationStatement(local, new CsMember(new CsThis(), "Ready")), test);

        Assert.True(TreeCleanup.Clean(input).Body.Statements is [CsDeclarationStatement, CsIf]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AdjacentGuardsShareTheBindingOnlyForASingleAssignmentTest(bool temporary)
    {
        var test = new CsLocal("present", new CsNamed("System", "Boolean"), temporary);
        var value = new CsVariable(new CsLocal("value", integer, false));
        var binding = new CsAssign(value, new CsLiteral(0, integer));
        var use = new CsReturn(value);
        var otherwise = new CsBlock([new CsReturn(new CsLiteral(1, integer))]);
        var result = TreeCleanup.Clean(Method(
            new CsIf(new CsVariable(test), new CsBlock([binding]), null),
            new CsIf(new CsVariable(test), new CsBlock([use]), otherwise)));

        if(temporary)
        {
            var joined = Assert.IsType<CsIf>(Assert.Single(result.Body.Statements));
            Assert.Equal<CsStatement>([binding, use], joined.Then.Statements);
            Assert.Same(otherwise.Statements[0], joined.Else!.Statements[0]);
        }
        else
        {
            Assert.Equal(2, result.Body.Statements.Length);
        }
    }

    [Fact]
    public void FirstDelegationBecomesTheInitializer()
    {
        var chain = new CsDelegation(new CsSignature(new CsNamed("Example", "Point"), "Point", null, false, [integer]), [new CsLiteral(0, integer)]);
        var cleaned = TreeCleanup.Clean(Method(chain));

        Assert.Same(chain, cleaned.Initializer);
        Assert.Empty(cleaned.Body.Statements);
    }

    [Fact]
    public void AQuotedFunctionAndItsSingleEvaluationFoldIntoTheCall()
    {
        var saved = new CsLocal("t", integer, true);
        var read = new CsCall(new CsMember(new CsThis(), "Read"), []);
        var body = new CsBlock([new CsDeclarationStatement(saved, read), new CsReturn(new CsVariable(saved))]);
        var lambda = new CsLambda([], body, false) { Quoted = true };
        var callback = new CsLocal("f", new CsNamed("Test", "Callback"), true);
        var call = new CsCall(new CsMember(new CsThis(), "Select"), [new CsVariable(callback)]);

        var result = TreeCleanup.Clean(Method(new CsDeclarationStatement(callback, lambda), new CsReturn(call)));

        Assert.True(result.Body.Statements is [CsReturn
        {
            Value: CsCall
            {
                Arguments: [CsLambda
                { Quoted: true, Body.Statements: [CsReturn { Value: var value }] }]
            }
        }] && value == read);
    }

    [Fact]
    public void AQuotedFunctionWithAnEffectBeforeTheResultIsRefused()
    {
        var effect = new CsEvaluate(new CsCall(new CsMember(new CsThis(), "Visit"), []));
        var lambda = new CsLambda([], new CsBlock([effect, new CsReturn(new CsLiteral(1, integer))]), false) { Quoted = true };

        var refusal = Assert.Throws<UnsupportedConstructException>(() => TreeCleanup.Clean(Method(new CsReturn(lambda))));

        Assert.Contains("lambda expression tree", refusal.Message);
    }
}