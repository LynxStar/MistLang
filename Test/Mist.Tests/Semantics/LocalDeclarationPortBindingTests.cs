using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class LocalDeclarationPortBindingTests
{
    [Theory]
    [InlineData("int placed = source;", false, false, false)]
    [InlineData("readonly var placed = source;", true, false, false)]
    [InlineData("readonly ref int placed = source;", true, true, false)]
    [InlineData("ref var placed = source;", false, true, false)]
    [InlineData("var _ = source;", false, false, true)]
    [InlineData("readonly ref int placed;", true, true, false)]
    public void TheLocalFormSetsItsReadonlyAndDiscardFlags(string text, bool readOnly, bool byRef, bool discard)
    {
        var fragments = new BindingFragments();
        var integer = fragments.Built.Type("Int32");
        _ = fragments.Local("source", integer);

        var statement = Assert.IsType<LocalDeclarationStatement>(fragments.BindStatement(text));

        Assert.Same(integer, statement.Local.Type);
        Assert.Equal(readOnly, statement.Local.IsReadonly);
        Assert.Equal(byRef, statement.Local.IsRef);
        Assert.Equal(discard, statement.Local.IsDiscard);
        string[] expected = byRef && statement.Initializer is null ? ["MIST0374"] : [];
        Assert.Equal(expected, fragments.Errors().Select(error => error.Number.Value));
    }

    [Theory]
    [InlineData("with var key = source;", "key", true)]
    [InlineData("with int key = source;", "key", true)]
    [InlineData("with int _ = source;", "source", true)]
    [InlineData("with source;", "source", true)]
    [InlineData("with (source) { }", "source", false)]
    public void OnlyDeclarationFormsClaimTheRemainingStatements(string head, string read, bool scopesTail)
    {
        var fragments = new BindingFragments();
        var source = Assert.IsType<LocalReferenceExpression>(fragments.Local("source", fragments.Built.Type("Int32")));

        var body = fragments.BindStatements($"{head} var retained = {read};");
        var scope = Assert.IsType<WithBlockStatement>(body.Statements[0]);
        var retained = Assert.IsType<LocalDeclarationStatement>(
            scopesTail ? Assert.Single(scope.Body.Statements) : body.Statements[1]);
        var reference = Assert.IsType<LocalReferenceExpression>(retained.Initializer);

        Assert.Equal(scopesTail ? 1 : 2, body.Statements.Count);
        Assert.Same(read == "key" ? scope.Binding : source.Local, reference.Local);
        Assert.Empty(fragments.Errors());
    }
}