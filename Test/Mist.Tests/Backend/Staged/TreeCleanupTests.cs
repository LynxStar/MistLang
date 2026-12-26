using Mist.Backends.CSharpTranspiler.Staged;
using Mist.ProgramModel.Model.Enums;

namespace Mist.Tests.Backend.Staged;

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
    public void OnlyAdjacentSingleUseTemporariesFold()
    {
        var local = new CsLocal("t", integer, true);
        var call = new CsCall(new CsMember(new CsThis(), "Read"), []);
        var declare = new CsDeclarationStatement(local, call);
        var use = new CsReturn(new CsVariable(local));

        var folded = TreeCleanup.Clean(Method(declare, use));
        Assert.Equal(new CsReturn(call), Assert.Single(folded.Body.Statements));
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

    [Fact]
    public void FirstDelegationBecomesTheInitializer()
    {
        var chain = new CsDelegation(new CsSignature(new CsNamed("Example", "Point"), "Point", null, false, [integer]), [new CsLiteral(0, integer)]);
        var cleaned = TreeCleanup.Clean(Method(chain));

        Assert.Same(chain, cleaned.Initializer);
        Assert.Empty(cleaned.Body.Statements);
    }
}