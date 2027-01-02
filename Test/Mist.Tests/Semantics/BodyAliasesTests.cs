using System.Reflection;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Scopes;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class BodyAliasesTests
{
    private readonly IMistType narrow = HandBuiltModel.Class("Narrow");
    private readonly BodyScope outer = new(new Scope(null));
    private readonly LocalVariable n;
    private readonly LocalVariable m;
    private readonly LocalVariable r;
    private readonly LocalVariable q;

    public BodyAliasesTests()
    {
        n = Narrowed("n");
        m = Narrowed("m");
        r = Narrowed("r");
        q = Narrowed("q");
    }

    [Theory]
    [InlineData("n", "nrq")]
    [InlineData("r", "nrq")]
    [InlineData("q", "q")]
    [InlineData("m", "m")]
    public void AWriteThroughAnInnerAliasEndsOnlyTheNamesOfItsStorage(string written, string ended)
    {
        outer.Alias(r, n, whole: true);
        var inner = Inside(outer);
        inner.Alias(q, r, whole: false);

        BodyScope.Forget(inner, Named(written));

        AssertEnded(inner, ended);
        AssertEnded(outer, "");
    }

    [Fact]
    public void AWriteInsideTheRootEndsItsPartsAndTheirAliasesButNotAnAliasOfTheWhole()
    {
        outer.Alias(m, n, whole: true);
        outer.Alias(q, n, whole: false);
        outer.Alias(r, q, whole: true);

        BodyScope.ForgetInside(outer, n);

        AssertEnded(outer, "rq");
    }

    [Theory]
    [InlineData("m", "nmr")]
    [InlineData("n", "nmr")]
    [InlineData("q", "q")]
    public void AReboundNameJoinsTheStorageItNamedAndTheStorageItNames(string written, string ended)
    {
        outer.Alias(r, n, whole: true);
        BodyScope.Rebind(Inside(outer), r, m);
        NarrowAgain();

        BodyScope.Forget(outer, Named(written));

        AssertEnded(outer, ended);
    }

    [Fact]
    public void ASettledWriteDoesNotEndAFreshNarrowing()
    {
        BodyScope.Forget(Inside(outer), n);
        outer.Settle();
        AssertEnded(outer, "n");
        outer.Narrow(n, narrow);

        outer.Settle();

        AssertEnded(outer, "");
    }

    [Fact]
    public void ARebindEndsBothStoragesInTheInnerScopeImmediately()
    {
        outer.Alias(r, n, whole: true);
        var inner = Inside(outer);

        BodyScope.Rebind(inner, r, m);

        AssertEnded(inner, "nmr");
        AssertEnded(outer, "");
    }

    [Fact]
    public void ARebindToNoKnownStorageEndsTheAliasAndLinksNothing()
    {
        BodyScope.Rebind(outer, r, null);
        AssertEnded(outer, "r");
        NarrowAgain();

        BodyScope.Forget(outer, m);

        AssertEnded(outer, "m");
    }

    [Fact]
    public void AShadowingLocalLeavesTheOneItHidesNarrowed()
    {
        var inner = Inside(outer);
        var shadow = Declared(inner, "n");
        inner.Narrow(shadow, narrow);

        BodyScope.Forget(inner, ["n"]);
        outer.Settle();

        Assert.Null(BodyScope.NarrowedIn(inner, shadow));
        AssertEnded(inner, "");
    }

    [Fact]
    public void NamesThatClaimToBeEqualAreStillTwoNames()
    {
        var first = new Lookalike(narrow);
        var second = new Lookalike(narrow);
        outer.Narrow(first, narrow);
        outer.Narrow(second, narrow);

        BodyScope.Forget(outer, first);

        Assert.Null(BodyScope.NarrowedIn(outer, first));
        Assert.Same(narrow, BodyScope.NarrowedIn(outer, second));
    }

    [Theory]
    [InlineData(false, false, "", "n")]
    [InlineData(true, false, "", "n")]
    [InlineData(false, true, "mrq", "nmrq")]
    [InlineData(true, true, "mrq", "nmr")]
    public void OnlyAnAppliedTrialChangesWhatItsParentForgets(bool nested, bool applied, string atOnce, string afterAWrite)
    {
        var changes = new BodyScope.Changes(outer, nested);
        var trial = changes.Fork();
        trial.Alias(q, n, whole: false);
        BodyScope.Rebind(trial, r, m);
        BodyScope.ForgetInside(trial, n);
        BodyScope.Rebind(trial, m, n);
        trial.Narrow(n, narrow);
        AssertEnded(outer, "");

        if(applied)
        {
            changes.Apply();
        }

        outer.Settle();
        outer.Narrow(n, narrow);
        AssertEnded(outer, atOnce);
        NarrowAgain();
        BodyScope.Forget(outer, n);
        AssertEnded(outer, afterAWrite);
    }

    [Fact]
    public void TheScopeReadsTheAliasFactsOfTheSelectedTarget()
    {
        var target = typeof(BodyAliasesTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ProgramModelTarget").Value;

        Assert.All(
            [typeof(BodyAliases), typeof(AliasFacts), ((IAliasBody)outer).Facts.GetType(), .. typeof(BodyScope).GetInterfaces(), .. typeof(LocalVariable).GetInterfaces()],
            type => Assert.Equal(target, type.Assembly.GetName().Name));
    }

    private LocalVariable Narrowed(string name)
    {
        var local = Declared(outer, name);
        outer.Narrow(local, narrow);
        return local;
    }

    private LocalVariable Declared(BodyScope scope, string name)
    {
        var local = new LocalVariable(name, narrow);
        scope.DeclareLocal(local, HandBuiltModel.Node(), new DiagnosticBag());
        return local;
    }

    private static BodyScope Inside(BodyScope scope)
    {
        return new BodyScope(new Scope(scope));
    }

    private LocalVariable Named(string name)
    {
        return outer.Locals[name];
    }

    private void NarrowAgain()
    {
        foreach(var local in new[] { n, m, r, q })
        {
            outer.Narrow(local, narrow);
        }
    }

    private void AssertEnded(BodyScope scope, string names)
    {
        Assert.Equal(names, string.Concat(new[] { n, m, r, q }.Where(local => BodyScope.NarrowedIn(scope, local) is null).Select(local => local.Name)));
    }

    private sealed class Lookalike(IMistType type) : LocalVariable("same", type)
    {
        public override bool Equals(object? obj)
        {
            return obj is Lookalike;
        }

        public override int GetHashCode()
        {
            return 0;
        }
    }
}