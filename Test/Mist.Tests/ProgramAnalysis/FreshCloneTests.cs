using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class FreshCloneTests
{
    [Theory]
    [InlineData("construction")]
    [InlineData("default")]
    [InlineData("local-written-through-its-fields")]
    [InlineData("coalesce-of-fresh-values")]
    [InlineData("recursion-through-its-own-clone")]
    [InlineData("slot-call-in-a-generic-helper")]
    [InlineData("this-of-a-copyable-struct")]
    [InlineData("fresh-helper-result")]
    [InlineData("local-holding-a-fresh-helper-result")]
    [InlineData("mutually-recursive-fresh-helpers")]
    [InlineData("fresh-getter")]
    [InlineData("fresh-user-operator")]
    [InlineData("closed-copy-of-a-fresh-extension-method")]
    [InlineData("method-group-held-but-not-stored")]
    [InlineData("extension-method-writing-its-receiver")]
    [InlineData("extension-property-reading-its-receiver")]
    [InlineData("pure-extension-method-with-a-plain-result")]
    [InlineData("user-operator-borrowing-its-operands")]
    [InlineData("setter-that-keeps-nothing")]
    [InlineData("indexer-on-a-fresh-local-that-keeps-nothing")]
    [InlineData("pattern-binding-of-a-fresh-local")]
    [InlineData("switch-of-fresh-values")]
    public void AFreshReturnIsAdmitted(string fragment)
    {
        Assert.Empty(new FreshCloneFragments().Analyze(fragment));
    }

    [Theory]
    [InlineData("static-field", "field 'Shared' is storage other references reach")]
    [InlineData("this-of-a-class", "'this' is the receiver")]
    [InlineData("this-of-a-struct-holding-a-changeable-object", "'this' is the receiver")]
    [InlineData("copy-of-this-in-a-struct", "local 'copy'")]
    [InlineData("bodiless-call", "'Make' is not shown to return a fresh value")]
    [InlineData("helper-with-one-shared-return", "'Make' is not shown to return a fresh value")]
    [InlineData("local-handed-to-a-method", "local 'c'")]
    [InlineData("local-stored-in-a-field", "local 'c'")]
    [InlineData("local-captured-by-a-lambda", "local 'c'")]
    [InlineData("construction-leaking-this", "not a value this body creates")]
    [InlineData("owned-clone-taking-this-owned", "'this' is the receiver")]
    [InlineData("abstract-default-body", "'Make' is not shown to return a fresh value")]
    [InlineData("extension-clone-returning-its-receiver", "'self' is the receiver")]
    [InlineData("copied-through-another-local", "local 'c'")]
    [InlineData("copied-through-a-pattern-binding", "local 'c'")]
    [InlineData("captured-by-a-stored-method-group", "local 'c'")]
    [InlineData("given-to-a-leaking-setter", "local 'c'")]
    [InlineData("used-as-an-indexer-argument", "local 'c'")]
    [InlineData("given-to-a-user-operator", "local 'c'")]
    [InlineData("given-to-a-compound-user-operator", "local 'c'")]
    [InlineData("stored-through-a-ref-parameter", "'Make' is not shown to return a fresh value")]
    [InlineData("stored-through-a-ref-local", "local 'c'")]
    [InlineData("stored-through-a-switch-arm", "local 'c'")]
    [InlineData("stored-through-a-coalesce", "local 'c'")]
    [InlineData("struct-copy-stored", "local 'b'")]
    [InlineData("extension-method-keeping-its-receiver", "local 'c'")]
    [InlineData("extension-property-keeping-its-receiver", "local 'c'")]
    [InlineData("pure-member-handing-back-its-receiver", "local 'c'")]
    [InlineData("ref-returning-call", "'Slot' is not shown to return a fresh value")]
    [InlineData("mapped-filler", "'this' is the receiver")]
    public void AReturnThatIsNotFreshIsRefusedAtTheReturn(string fragment, string reason)
    {
        var diagnostic = Assert.Single(new FreshCloneFragments().Analyze(fragment));

        Assert.Equal("MIST0543", diagnostic.Number.Value);
        Assert.Contains(reason, diagnostic.Message, StringComparison.Ordinal);
        Assert.Equal(38, diagnostic.Position().Start.Column);
    }

    [Fact]
    public void OnlyTheReturnThatIsNotFreshIsReported()
    {
        var diagnostic = Assert.Single(new FreshCloneFragments().Analyze("only-the-unfresh-return"));

        Assert.Equal(38, diagnostic.Position().Start.Column);
    }

    [Theory]
    [InlineData("owned-types-clone")]
    [InlineData("lambda-return")]
    [InlineData("static-clone")]
    [InlineData("parameterised-clone")]
    [InlineData("extension-clone-of-an-owned-type")]
    public void AMemberTheRuleDoesNotGovernIsNotJudged(string fragment)
    {
        Assert.Empty(new FreshCloneFragments().Analyze(fragment));
    }

    [Theory]
    [InlineData("an-extension-call-that-keeps-nothing")]
    [InlineData("an-extension-property-read-that-keeps-nothing")]
    [InlineData("a-user-operator-borrowing-its-operands")]
    public void AnOwnedReturnIsNotLostToAUseThatKeepsNothing(string use)
    {
        Assert.Empty(new FreshCloneFragments().OwnedReturnAfter(use));
    }

    [Fact]
    public void AnOrdinaryOwnedCloneIsAlsoJudgedAsAnOwnedReturn()
    {
        Assert.Equal("MIST0263", Assert.Single(new FreshCloneFragments().OwnedReturnsOf("owned-clone-returning-a-shared-field")).Number.Value);
    }
}